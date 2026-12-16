// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

using IronPython.Compiler.Ast;
using IronPython.Runtime;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

using TypeParameterExpression = IronPython.Compiler.Ast.TypeParameterExpression;

namespace IronPython.Compiler {
    // this file is your friend (check the python version that is being developed against)
    // https://raw.githubusercontent.com/python/cpython/v3.4.10/Grammar/Grammar
    // the parser itself should match the grammar rules in this file. the closer it is, the easier it is to add new
    // features and fix bugs since the code flow can be read alongside the rules in the file.
    //
    // it's not entirely clear whether there is a name for the syntax used in this file, however i found this helpful
    // http://matt.might.net/articles/grammars-bnf-ebnf/
    //   '|' is or rather than '/'
    //   * means repetition of 0 or more
    //   # starts a comment
    // that's probably about all you need to know to get stuck in.

    public partial class Parser : IDisposable { // TODO: remove IDisposable
        // immutable properties:
        private readonly Tokenizer _tokenizer;

        // mutable properties:
        private ErrorSink _errors;
        private ParserSink _sink;

        // resettable properties:
        private SourceUnit _sourceUnit;

        /// <summary>
        /// Language features initialized on parser construction and possibly updated during parsing.
        /// The code can set the language features (e.g. "from __future__ import division").
        /// </summary>
        private ModuleOptions _languageFeatures;

        // state:
        private TokenWithSpan _token;
        private TokenWithSpan _lookahead;
        private readonly Queue<TokenWithSpan> _bufferedLookahead = new();
        private Stack<FunctionDefinition> _functions;
        private Stack<ClassDefinition> _classes;
        private Dictionary<FunctionDefinition, int> _functionClassDepth;
        private bool _inAnnotationScope;
        private int _inTypeParameterExpression;
        private Stack<QualifiedScope> _qualifiedScopes;
        private bool _fromFutureAllowed;
        private string _privatePrefix;
        private bool _parsingStarted, _allowIncomplete;
        internal bool AllowTopLevelAwait { get; set; }
        internal bool AllowTopLevelFlowControl { get; set; }
        private bool _inLoop, _inFinally, _inFinallyLoop;
        private int _inTryExcept;
        private bool _hasNamedExpressions, _hasStarExpressions;
        private bool _parsingConditionalElse;
        private string _pendingDuplicateParameter;
        private int _generatorExpressionDepth;
        private bool _generatorExpressionIsAsync;
        private bool _containsTopLevelYield;
        private SourceCodeReader _sourceReader;
        private string _sourceCode;
        private bool _sourceCodeContainsDollar;
        private int _errorCode;
        private readonly CompilerContext _context;
        private PythonAst _globalParent;
        private readonly int _featureVersion;

        private static readonly char[] newLineChar = new char[] { '\n' };
        private static readonly char[] whiteSpace = { ' ', '\t' };
        private static readonly ConditionalWeakTable<SourceUnit, string>
            SourceCodeCache = new();

        #region Construction

        private Parser(CompilerContext context, Tokenizer tokenizer, ErrorSink errorSink, ParserSink parserSink, ModuleOptions languageFeatures) {
            ContractUtils.RequiresNotNull(tokenizer, nameof(tokenizer));
            ContractUtils.RequiresNotNull(errorSink, nameof(errorSink));
            ContractUtils.RequiresNotNull(parserSink, nameof(parserSink));

            tokenizer.ErrorSink = new TokenizerErrorSink(this);

            _tokenizer = tokenizer;
            ErrorSink = errorSink;
            ParserSink = parserSink;
            _context = context;
            AllowTopLevelAwait =
                (context.Options as PythonCompilerOptions)?.AllowTopLevelAwait
                ?? false;
            _featureVersion =
                (context.Options as PythonCompilerOptions)?.FeatureVersion
                ?? -1;

            Reset(tokenizer.SourceUnit, languageFeatures);
        }

        public static Parser CreateParser(
            CompilerContext context,
            PythonOptions options,
            string sourceCode = null) {
            ContractUtils.RequiresNotNull(context, nameof(context));
            ContractUtils.RequiresNotNull(options, nameof(options));

            PythonCompilerOptions compilerOptions = context.Options as PythonCompilerOptions;
            if (options == null) {
                throw new ValueErrorException(Resources.PythonContextRequired);
            }

            SourceCodeReader reader;

            try {
                reader = context.SourceUnit.GetReader();

                if (compilerOptions.SkipFirstLine) {
                    reader.ReadLine();
                }
            } catch (IOException e) {
                context.Errors.Add(context.SourceUnit, e.Message, SourceSpan.Invalid, 0, Severity.Error);
                throw;
            }

            Tokenizer tokenizer = new Tokenizer(context.Errors, compilerOptions);

            tokenizer.Initialize(null, reader, context.SourceUnit, SourceLocation.MinValue);

            Parser result = new Parser(context, tokenizer, context.Errors, context.ParserSink, compilerOptions.Module);
            result._sourceReader = reader;
            result._sourceCode = sourceCode;
            return result;
        }

        #endregion

        #region Public parser interface

        public PythonAst ParseFile(bool makeModule) {
            return ParseFile(makeModule, false);
        }

        //single_input: Newline | simple_stmt | compound_stmt Newline
        //eval_input: testlist Newline* ENDMARKER
        //file_input: (Newline | stmt)* ENDMARKER
        public PythonAst ParseFile(bool makeModule, bool returnValue) {
            try {
                return ParseFileWorker(makeModule, returnValue);
            } catch (DecoderFallbackException dfe) {
                throw BadSourceError(dfe);
            }
        }

#nullable enable

        internal bool TryParseExpression(string code, [NotNullWhen(true)] out Expression? expression) {
            var sourceUnit = DefaultContext.DefaultPythonContext.CreateSnippet(
                "(" + code + ")",
                _context.SourceUnit.Path,
                SourceCodeKind.Expression);
            var context = new CompilerContext(
                sourceUnit,
                _context.Options,
                ThrowingErrorSink.Default,
                _context.ParserSink);
            using var parser = CreateParser(context, new PythonOptions());
            PythonAst ast;
            try {
                ast = parser.ParseSingleStatement();
            } catch (SyntaxErrorException error) {
                if (error.Message.StartsWith(
                    "f-string: valid expression required",
                    StringComparison.Ordinal)) {
                    throw;
                }
                expression = null;
                return false;
            }
            _hasNamedExpressions |= !ast.SkipNamedExpressionCheck;
            _hasStarExpressions |= !ast.SkipStarredExpressionCheck;
            ExpressionStatement? statement = null;
            if (parser.ErrorCode == 0) {
                statement = ast.Body as ExpressionStatement;
            }
            expression = statement?.Expression;
            if (expression is ParenthesisExpression paren) expression = paren.Expression;
            if (expression is not null) {
                expression.SetLoc(ast, expression.IndexSpan);
            }
            if (parser._containsTopLevelYield) {
                FunctionDefinition current = CurrentFunction;
                if (current is not null) {
                    current.IsGenerator = true;
                    current.GeneratorStop |= parser.GeneratorStop;
                }
            }
            return !(expression is null);
        }

        internal void AttachExpression(Expression expression) {
            expression.SetLoc(_globalParent, expression.IndexSpan);
        }

        internal PythonAst GlobalParent => _globalParent;

        internal void AttachExpression(
            Expression expression,
            int start,
            int end) {
            expression.SetLoc(_globalParent, start, end);
        }

        internal SyntaxErrorException SyntaxErrorAt(
            string message,
            int start,
            int end,
            int errorCode = ErrorCodes.SyntaxError) {
            return new SyntaxErrorException(
                message,
                _context.SourceUnit,
                new SourceSpan(
                    _tokenizer.IndexToLocation(start),
                    _tokenizer.IndexToLocation(end)),
                errorCode,
                Severity.FatalError);
        }

#nullable restore

        //[stmt_list] Newline | compound_stmt Newline
        //stmt_list ::= simple_stmt (";" simple_stmt)* [";"]
        //compound_stmt: if_stmt | while_stmt | for_stmt | try_stmt | funcdef | classdef
        //Returns a simple or coumpound_stmt or null if input is incomplete
        /// <summary>
        /// Parse one or more lines of interactive input
        /// </summary>
        /// <returns>null if input is not yet valid but could be with more lines</returns>
        public PythonAst ParseInteractiveCode(out ScriptCodeParseResult properties) {
            bool parsingMultiLineCmpdStmt;
            bool isEmptyStmt = false;

            properties = ScriptCodeParseResult.Complete;

            _globalParent = new PythonAst(false, _languageFeatures, true, _context);
            StartParsing();
            Statement ret = InternalParseInteractiveInput(out parsingMultiLineCmpdStmt, out isEmptyStmt);

            if (_errorCode == 0) {
                if (isEmptyStmt) {
                    properties = ScriptCodeParseResult.Empty;
                } else if (parsingMultiLineCmpdStmt) {
                    properties = ScriptCodeParseResult.IncompleteStatement;
                }

                if (isEmptyStmt) {
                    return null;
                }

                return FinishParsing(ret);
            } else {
                if (parsingMultiLineCmpdStmt
                    && (_tokenizer.GroupingLevel > 0
                        || _tokenizer.EndContinues)) {
                    properties = ScriptCodeParseResult.IncompleteStatement;
                    return null;
                }

                if ((_errorCode & ErrorCodes.IncompleteMask) != 0) {
                    if (parsingMultiLineCmpdStmt) {
                        properties = ScriptCodeParseResult.IncompleteStatement;
                        return null;
                    }

                    if ((_errorCode & ErrorCodes.IncompleteToken) != 0) {
                        properties = ScriptCodeParseResult.IncompleteToken;
                        return null;
                    }

                    if ((_errorCode & ErrorCodes.IncompleteStatement) != 0) {
                        if (parsingMultiLineCmpdStmt) {
                            properties = ScriptCodeParseResult.IncompleteStatement;
                        } else {
                            properties = ScriptCodeParseResult.IncompleteToken;
                        }
                        return null;
                    }
                }

                properties = ScriptCodeParseResult.Invalid;
                return null;
            }
        }

        private PythonAst FinishParsing(Statement ret) {
            var res = _globalParent;
            _globalParent = null;
            var lineLocs = _tokenizer.GetLineLocations();
            // update line mapping
            if (_sourceUnit.HasLineMapping) {
                List<int> newLineMapping = new List<int>();
                int last = 0;
                for (int i = 0; i < lineLocs.Length; i++) {
                    while (newLineMapping.Count < i) {
                        newLineMapping.Add(last);
                    }
                    last = lineLocs[i] + 1;
                    newLineMapping.Add(lineLocs[i]);
                }

                lineLocs = newLineMapping.ToArray();
            }
            res.ParsingFinished(lineLocs, ret, _languageFeatures);
            res.SkipNamedExpressionCheck = !_hasNamedExpressions;
            res.SkipStarredExpressionCheck = !_hasStarExpressions;
            _hasNamedExpressions = _hasStarExpressions = false;

            return res;
        }

        public PythonAst ParseSingleStatement() {
            try {
                _globalParent = new PythonAst(false, _languageFeatures, true, _context);
                StartParsing();

                MaybeEatNewLine();
                Statement statement = ParseStmt();
                EatEndOfInput();
                return FinishParsing(statement);
            } catch (DecoderFallbackException dfe) {
                throw BadSourceError(dfe);
            }
        }

        public PythonAst ParseTopExpression() {
            try {
                // TODO: move from source unit  .TrimStart(' ', '\t')
                _globalParent = new PythonAst(false, _languageFeatures, false, _context);
                ReturnStatement ret = new ReturnStatement(ParseTestListAsExpression());
                ret.SetLoc(_globalParent, ret.Expression.IndexSpan);
                return FinishParsing(ret);
            } catch (DecoderFallbackException dfe) {
                throw BadSourceError(dfe);
            }
        }

        /// <summary>
        /// Given the interactive text input for a compound statement, calculate what the
        /// indentation level of the next line should be
        /// </summary>
        public static int GetNextAutoIndentSize(string text, int autoIndentTabWidth) {
            ContractUtils.RequiresNotNull(text, nameof(text));

            Debug.Assert(text[text.Length - 1] == '\n');
            string[] lines = text.Split(newLineChar);
            if (lines.Length <= 1) return 0;
            string lastLine = lines[lines.Length - 2];

            // Figure out the number of white-spaces at the start of the last line
            int startingSpaces = 0;
            while (startingSpaces < lastLine.Length && lastLine[startingSpaces] == ' ')
                startingSpaces++;

            // Assume the same indent as the previous line
            int autoIndentSize = startingSpaces;
            // Increase the indent if this looks like the start of a compounds statement.
            // Ideally, we would ask the parser to tell us the exact indentation level
            if (lastLine.TrimEnd(whiteSpace).EndsWith(':'))
                autoIndentSize += autoIndentTabWidth;

            return autoIndentSize;
        }

#nullable enable

        public ErrorSink ErrorSink {
            get {
                return _errors;
            }
            set {
                ContractUtils.RequiresNotNull(value, nameof(value));
                _errors = value;
            }
        }

        public ParserSink? ParserSink {
            get {
                return _sink;
            }
            set {
                _sink = value == ParserSink.Null ? null : value;
            }
        }

#nullable restore

        public int ErrorCode {
            get { return _errorCode; }
        }

        public void Reset(SourceUnit sourceUnit, ModuleOptions languageFeatures) {
            ContractUtils.RequiresNotNull(sourceUnit, nameof(sourceUnit));

            _sourceUnit = sourceUnit;
            _languageFeatures = languageFeatures;
            _token = new TokenWithSpan();
            _lookahead = new TokenWithSpan();
            _bufferedLookahead.Clear();
            _fromFutureAllowed = true;
            _functions = null;
            _classes = null;
            _qualifiedScopes = null;
            _privatePrefix = null;

            _parsingStarted = false;
            _errorCode = 0;
        }

        public void Reset() {
            Reset(_sourceUnit, _languageFeatures);
        }

        #endregion

        #region Error Reporting

        private void RequireFeatureVersion(int minor, string feature) {
            if (_featureVersion >= 0 && _featureVersion < minor) {
                ReportSyntaxError(
                    _lookahead.Span.Start,
                    _lookahead.Span.End,
                    $"{feature} requires Python 3.{minor} or greater",
                    ErrorCodes.SyntaxError);
            }
        }

        private void ReportSyntaxError(TokenWithSpan t, int errorCode = ErrorCodes.SyntaxError) {
            ReportSyntaxError(t.Token, t.Span, errorCode, true);
        }

        private void ReportSyntaxError(Token t, IndexSpan span, int errorCode, bool allowIncomplete) {
            var start = span.Start;
            var end = span.End;

            if (allowIncomplete && (t.Kind == TokenKind.EndOfFile || (_tokenizer.IsEndOfFile && (t.Kind == TokenKind.Dedent || t.Kind == TokenKind.NLToken)))) {
                errorCode |= ErrorCodes.IncompleteStatement;
            }

            string msg = GetErrorMessage(t, errorCode);
            if (msg.Contains("{0}", StringComparison.Ordinal)) {
                msg = string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    msg,
                    t.Image);
            }

            ReportSyntaxError(start, end, msg, errorCode);
        }

        private string GetErrorMessage(Token t, int errorCode) {
            string msg;
            if ((errorCode & ~ErrorCodes.IncompleteMask) == ErrorCodes.IndentationError) {
                msg = Resources.ExpectedIndentation;
            } else if (t.Kind == TokenKind.EndOfFile) {
                msg = _tokenizer.UnclosedGrouping is { } open
                    ? $"'{open}' was never closed"
                    : "unexpected EOF while parsing";
            } else {
                msg = "invalid syntax";
            }

            return msg;
        }

        private void ReportSyntaxError(string message) {
            ReportSyntaxError(_lookahead.Span.Start, _lookahead.Span.End, message);
        }

        internal void ReportSyntaxError(int start, int end, string message, int errorCode = ErrorCodes.SyntaxError) {
            // save the first one, the next error codes may be induced errors:
            if (_errorCode == 0) {
                _errorCode = errorCode;
            }
            ErrorSink.Add(_sourceUnit,
                message,
                new SourceSpan(_tokenizer.IndexToLocation(start), _tokenizer.IndexToLocation(end)),
                errorCode,
                Severity.FatalError);
        }

        #endregion

        #region LL(1) Parsing

        private static bool IsPrivateName(string name) {
            return name.StartsWith("__", StringComparison.Ordinal) && !name.EndsWith("__", StringComparison.Ordinal);
        }

        private string FixName(string name) {
            if (_privatePrefix != null && IsPrivateName(name)) {
                name = "_" + _privatePrefix + name;
            }

            return name;
        }

        private string ReadName() {
            if (PeekToken() is NameToken n) {
                NextToken();
                return FixName(n.Name);
            }

            ReportSyntaxError(_lookahead);
            return null;
        }

        //stmt: simple_stmt | compound_stmt
        //compound_stmt: if_stmt | while_stmt | for_stmt | try_stmt | with_stmt | funcdef | classdef | decorated | async_stmt
        private Statement ParseStmt() {
            switch (PeekToken().Kind) {
                case TokenKind.KeywordIf:
                    return ParseIfStmt();
                case TokenKind.KeywordWhile:
                    return ParseWhileStmt();
                case TokenKind.KeywordFor:
                    return ParseForStmt();
                case TokenKind.KeywordTry:
                    return ParseTryStatement();
                case TokenKind.At:
                    return ParseDecorated();
                case TokenKind.KeywordDef:
                    return ParseFuncDef();
                case TokenKind.KeywordClass:
                    return ParseClassDef();
                case TokenKind.KeywordWith:
                    return ParseWithStmt();
                case TokenKind.KeywordAsync:
                    return ParseAsyncStmt();
                default:
                    if (IsMatchStatementStart()
                        || IsLooseMatchStatementStart()) {
                        RequireFeatureVersion(10, "pattern matching");
                        return ParseMatchStmt();
                    }
                    return ParseSimpleStmt();
            }
        }

        //simple_stmt: small_stmt (';' small_stmt)* [';'] Newline
        private Statement ParseSimpleStmt() {
            Statement s = ParseSmallStmt();
            if (MaybeEat(TokenKind.Semicolon)) {
                var start = s.StartIndex;
                List<Statement> l = new List<Statement>();
                l.Add(s);
                while (true) {
                    if (MaybeEatNewLine() || MaybeEat(TokenKind.EndOfFile)) {
                        break;
                    }

                    l.Add(ParseSmallStmt());

                    if (MaybeEat(TokenKind.EndOfFile)) {
                        // implies a new line
                        break;
                    } else if (!MaybeEat(TokenKind.Semicolon)) {
                        CheckLegacyPrintExec(l[^1]);
                        EatNewLine();
                        break;
                    }
                }
                Statement[] stmts = l.ToArray();

                SuiteStatement ret = new SuiteStatement(stmts);
                ret.SetLoc(_globalParent, start, stmts[stmts.Length - 1].EndIndex);
                return ret;
            } else if (!MaybeEat(TokenKind.EndOfFile)) {
                CheckLegacyPrintExec(s);
                if (!EatNewLine()) {
                    // error handling, make sure we're making forward progress
                    NextToken();
                }
            }
            return s;

            // Reports a legacy print/exec statement instead of a generic syntax error
            void CheckLegacyPrintExec(Statement stmt) {
                if (!PeekToken(TokenKind.NewLine) && stmt is ExpressionStatement { Expression: NameExpression { Name: "print" or "exec" } name }) {
                    // only report if the rest is a valid argument list
                    var expr = ParseTestListStarExpr();
                    if (_errorCode == 0) {
                        ReportSyntaxError(name.StartIndex, expr.EndIndex, $"Missing parentheses in call to '{name.Name}'. Did you mean {name.Name}(...)?");
                    }
                }
            }
        }

        /*
        small_stmt: expr_stmt | del_stmt | pass_stmt | flow_stmt | import_stmt | global_stmt | nonlocal_stmt | assert_stmt

        del_stmt: 'del' exprlist
        pass_stmt: 'pass'
        flow_stmt: break_stmt | continue_stmt | return_stmt | raise_stmt | yield_stmt
        break_stmt: 'break'
        continue_stmt: 'continue'
        return_stmt: 'return' [testlist]
        yield_stmt: yield_expr
        */
        private Statement ParseSmallStmt() {
            if (IsTypeAliasStatementStart()) {
                return ParseTypeAliasStmt();
            }

            if (_lookahead.Token is NameToken { Name: "lazy" }
                && PeekLookahead(1).Token.Kind
                    is TokenKind.KeywordImport or TokenKind.KeywordFrom) {
                NextToken();
                return ParseLazyImportStmt();
            }

            if (_lookahead.Token is NameToken { Name: "case" }
                && PeekLookahead(1).Token.Kind
                    != TokenKind.LeftParenthesis
                && LooksLikeCaseClause()) {
                ReportSyntaxError(
                    "case statement must be inside match statement");
            }

            switch (PeekToken().Kind) {
                case TokenKind.KeywordPass:
                    return FinishSmallStmt(new EmptyStatement());
                case TokenKind.KeywordBreak:
                    if (!_inLoop && !AllowTopLevelFlowControl) {
                        ReportSyntaxError("'break' outside loop");
                    }
                    return FinishSmallStmt(new BreakStatement());
                case TokenKind.KeywordContinue:
                    if (!_inLoop && !AllowTopLevelFlowControl) {
                        ReportSyntaxError("'continue' not properly in loop");
                    }
                    return FinishSmallStmt(new ContinueStatement());
                case TokenKind.KeywordReturn:
                    return ParseReturnStmt();
                case TokenKind.KeywordFrom:
                    return ParseFromImportStmt();
                case TokenKind.KeywordImport:
                    return ParseImportStmt();
                case TokenKind.KeywordGlobal:
                    return ParseGlobalStmt();
                case TokenKind.KeywordNonlocal:
                    return ParseNonLocalStmt();
                case TokenKind.KeywordRaise:
                    return ParseRaiseStmt();
                case TokenKind.KeywordAssert:
                    return ParseAssertStmt();
                case TokenKind.KeywordDel:
                    return ParseDelStmt();
                case TokenKind.KeywordYield:
                    return ParseYieldStmt();
                case TokenKind.KeywordElseIf:
                    ReportSyntaxError(
                        "'elif' block follows an 'else' block");
                    NextToken();
                    return ErrorStmt();
                default:
                    TryReportMisspelledKeyword();
                    return ParseExprStmt();
            }
        }

        private Statement ParseLazyImportStmt() {
            Statement statement = PeekToken().Kind switch {
                TokenKind.KeywordImport => ParseImportStmt(),
                TokenKind.KeywordFrom => ParseFromImportStmt(),
                _ => ErrorStmt()
            };
            bool isFrom = statement is FromImportStatement;
            FunctionDefinition lazyFunction = CurrentFunction;
            int lazyFunctionDepth =
                lazyFunction is not null
                && _functionClassDepth is not null
                && _functionClassDepth.TryGetValue(
                    lazyFunction,
                    out int functionDepth)
                    ? functionDepth
                    : -1;
            if (CurrentClassDepth > 0
                && CurrentClassDepth > lazyFunctionDepth) {
                ReportSyntaxError(
                    isFrom
                        ? "lazy from ... import not allowed inside classes"
                        : "lazy import not allowed inside classes");
            } else if (lazyFunction is not null) {
                ReportSyntaxError(
                    isFrom
                        ? "lazy from ... import not allowed inside functions"
                        : "lazy import not allowed inside functions");
            } else if (_inTryExcept > 0) {
                ReportSyntaxError(
                    isFrom
                        ? "lazy from ... import not allowed inside try/except blocks"
                        : "lazy import not allowed inside try/except blocks");
            } else if (statement is FromImportStatement {
                    Names: var fromNames
                }
                && fromNames == FromImportStatement.Star) {
                ReportSyntaxError(
                    "lazy from ... import * is not allowed");
            }
            Statement lazyStatement = statement switch {
                ImportStatement import => new ImportStatement(
                    import.Names.Cast<ModuleName>().ToArray(),
                    import.AsNames.ToArray(),
                    isLazy: true),
                FromImportStatement import => new FromImportStatement(
                    (ModuleName)import.Root,
                    import.Names.ToArray(),
                    import.AsNames.ToArray(),
                    import.IsFromFuture,
                    isLazy: true),
                _ => statement
            };
            if (!ReferenceEquals(lazyStatement, statement)) {
                lazyStatement.SetLoc(
                    _globalParent,
                    statement.IndexSpan);
            }
            return lazyStatement;
        }

        // del_stmt: "del" exprlist
        //  for error reporting reasons we allow any expression and then report the bad
        //  delete node when it fails
        private Statement ParseDelStmt() {
            NextToken();
            var start = GetStart();
            List<Expression> l = ParseExprList(out _);
            foreach (Expression e in l) {
                ValidateDeleteExpression(e, parenthesized: false);
            }

            DelStatement ret = new DelStatement(l.ToArray());
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private void ValidateDeleteExpression(
            Expression expression,
            bool parenthesized) {
            while (expression is ParenthesisExpression parenthesis) {
                expression = parenthesis.Expression;
                parenthesized = true;
            }

            if (expression is SequenceExpression sequence) {
                foreach (Expression item in sequence.Items) {
                    ValidateDeleteExpression(item, parenthesized: false);
                }
                return;
            }

            string error = parenthesized
                && expression is StarredExpression
                    ? "cannot use starred expression here"
                    : expression.CheckDelete();
            if (error is null) {
                return;
            }
            if (expression is UnaryExpression
                or BinaryExpression
                or OrExpression
                or AndExpression) {
                error = "cannot delete expression";
            } else if (expression is ConditionalExpression) {
                error = "cannot delete conditional";
            } else if (expression is ConstantExpression {
                    Value: null
                }) {
                error = "cannot delete None";
            }
            ReportSyntaxError(
                expression.StartIndex,
                expression.EndIndex,
                error,
                ErrorCodes.SyntaxError);
        }

        // return_stmt: 'return' [testlist]
        private Statement ParseReturnStmt() {
            if (CurrentFunction == null && !AllowTopLevelFlowControl) {
                ReportSyntaxError(IronPython.Resources.MisplacedReturn);
            }
            NextToken();
            Expression expr = null;
            var start = GetStart();
            if (!NeverTestToken(PeekToken())) {
                expr = ParseTestListStarExpr();
            }

            ReturnStatement ret = new ReturnStatement(expr);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private Statement FinishSmallStmt(Statement stmt) {
            NextToken();
            stmt.SetLoc(_globalParent, GetStart(), GetEnd());
            return stmt;
        }

        // yield_stmt: yield_expr
        private Statement ParseYieldStmt() {
            Eat(TokenKind.KeywordYield);

            // See Pep 342: a yield statement is now just an expression statement around a yield expression.
            Expression e = ParseYieldExpression();
            Debug.Assert(e != null); // caller already verified we have a yield.
            if (PeekToken(TokenKind.Assign)) {
                ReportSyntaxError(
                    e.StartIndex,
                    e.EndIndex,
                    "assignment to yield expression not possible");
            }

            Statement s = new ExpressionStatement(e);
            s.SetLoc(_globalParent, e.IndexSpan);
            return s;
        }

        /// <summary>
        /// Peek if the next token is a 'yield' and parse a yield expression. Else return null.
        ///
        /// Called w/ yield already eaten.
        /// </summary>
        /// <returns>A yield expression if present, else null. </returns>

        // yield_expr: 'yield' [yield_arg]
        // yield_arg: 'from' test | testlist

        private Expression ParseYieldExpression() {
            // Mark that this function is actually a generator.
            // If we're in a generator expression, then we don't have a function yet.
            //    g=((yield i) for i in range(5))
            // In that case, the genexp will mark IsGenerator.
            FunctionDefinition current = CurrentFunction;
            if (current != null) {
                current.IsGenerator = true;
                current.GeneratorStop = GeneratorStop;
            } else {
                _containsTopLevelYield = true;
            }

            var start = GetStart();

            Expression yieldExpression;
            if (MaybeEat(TokenKind.KeywordFrom)) {
                Expression yieldResult = ParseTest();
                yieldResult.SetLoc(_globalParent, start, GetEnd());
                yieldExpression = new YieldFromExpression(yieldResult);
            } else {
                // Parse expression list after yield. This can be:
                // 1) empty
                // 2) a single expression
                // 3) multiple expression, in which case it's wrapped in a tuple.
                Expression yieldResult = NeverTestToken(PeekToken())
                    ? null
                    : ParseTestListStarExpr();
                yieldExpression = new YieldExpression(yieldResult);
            }

            yieldExpression.SetLoc(_globalParent, start, GetEnd());
            return yieldExpression;
        }

        private Statement FinishAssignments(Expression right) {
            List<Expression> left = null;
            Expression singleLeft = null;

            while (MaybeEat(TokenKind.Assign)) {
                if (right.CheckAssign() is { } assignError) {
                    ReportSyntaxError(
                        right.StartIndex,
                        right.EndIndex,
                        FormatAssignmentError(right, assignError),
                        ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                }

                if (singleLeft == null) {
                    singleLeft = right;
                } else {
                    if (left == null) {
                        left = new List<Expression> { singleLeft };
                    }

                    left.Add(right);
                }

                right = MaybeEat(TokenKind.KeywordYield) ? ParseYieldExpression() : ParseTestListStarExpr();
            }

            var target = left?.ToArray() ?? new[] { singleLeft };

            Debug.Assert(target.Length > 0);
            Debug.Assert(target[0] != null);

            var assign = new AssignmentStatement(target, right);
            assign.SetLoc(_globalParent, target[0].StartIndex, right.EndIndex);
            return assign;
        }

        // expr_stmt: testlist_star_expr (annassign | augassign (yield_expr|testlist) | ('=' (yield_expr|testlist_star_expr))*)
        // augassign: ('+=' | '-=' | '*=' | '@=' | '/=' | '%=' | '&=' | '|=' | '^=' | '<<=' | '>>=' | '**=' | '//=')
        private Statement ParseExprStmt() {
            Expression ret = ParseTestListStarExpr();
            if (ret is ErrorExpression) {
                NextToken();
            }
            if (PeekToken().Kind == TokenKind.Name
                && (ret is ConstantExpression { Value: string }
                    or JoinedStringExpression)) {
                ReportSyntaxError(
                    "invalid syntax. Is this intended to be part of the string?");
            }

            // annassign
            if (MaybeEat(TokenKind.Colon)) {
                Expression annotationTarget = ret;
                while (annotationTarget is ParenthesisExpression paren) {
                    annotationTarget = paren.Expression;
                }
                if (annotationTarget is TupleExpression) {
                    ReportSyntaxError(
                        ret.StartIndex,
                        ret.EndIndex,
                        "only single target (not tuple) can be annotated",
                        ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                } else if (annotationTarget is ListExpression) {
                    ReportSyntaxError(
                        ret.StartIndex,
                        ret.EndIndex,
                        "only single target (not list) can be annotated",
                        ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                } else if (annotationTarget is not (NameExpression
                        or MemberExpression
                        or IndexExpression)) {
                    ReportSyntaxError(
                        ret.StartIndex,
                        ret.EndIndex,
                        "illegal target for annotation",
                        ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                } else if (annotationTarget.CheckAssign() is { } assignError) {
                    ReportSyntaxError(
                        ret.StartIndex,
                        ret.EndIndex,
                        assignError,
                        ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                }

                var annotation = DeferAnnotation(ParseTest());
                if (MaybeEat(TokenKind.Assign)) {
                    var right = ParseTest();
                    var assign = new AnnotatedAssignStatement(ret, annotation, right, ret is NameExpression);
                    assign.AnnotationSource = GetSourceText(annotation.IndexSpan);
                    assign.SetLoc(_globalParent, ret.StartIndex, right.EndIndex);
                    return assign;
                } else {
                    var assign = new AnnotatedAssignStatement(ret, annotation, null, ret is NameExpression);
                    assign.AnnotationSource = GetSourceText(annotation.IndexSpan);
                    assign.SetLoc(_globalParent, ret.IndexSpan);
                    return assign;
                }
            }

            if (PeekToken(TokenKind.Assign)) {
                return FinishAssignments(ret);
            }

            PythonOperator op = GetAssignOperator(PeekToken());
            if (op != PythonOperator.None) {
                NextToken();
                Expression rhs;

                if (MaybeEat(TokenKind.KeywordYield)) {
                    rhs = ParseYieldExpression();
                } else {
                    rhs = ParseTestList();
                }

                string assignError = ret.CheckAugmentedAssign();
                if (assignError != null) {
                    ReportSyntaxError(
                        ret.StartIndex,
                        ret.EndIndex,
                        FormatAugmentedAssignmentError(
                            ret,
                            assignError));
                }

                AugmentedAssignStatement aug = new AugmentedAssignStatement(op, ret, rhs);
                aug.SetLoc(_globalParent, ret.StartIndex, GetEnd());
                return aug;
            }

            Statement stmt = new ExpressionStatement(ret);
            stmt.SetLoc(_globalParent, ret.IndexSpan);
            return stmt;
        }

        private PythonOperator GetAssignOperator(Token t) {
            switch (t.Kind) {
                case TokenKind.AddEqual: return PythonOperator.Add;
                case TokenKind.SubtractEqual: return PythonOperator.Subtract;
                case TokenKind.MultiplyEqual: return PythonOperator.Multiply;
                case TokenKind.MatMultEqual: return PythonOperator.MatMult;
                case TokenKind.FloorDivideEqual: return PythonOperator.FloorDivide;
                case TokenKind.TrueDivideEqual: return PythonOperator.TrueDivide;
                case TokenKind.ModEqual: return PythonOperator.Mod;
                case TokenKind.BitwiseAndEqual: return PythonOperator.BitwiseAnd;
                case TokenKind.BitwiseOrEqual: return PythonOperator.BitwiseOr;
                case TokenKind.ExclusiveOrEqual: return PythonOperator.Xor;
                case TokenKind.LeftShiftEqual: return PythonOperator.LeftShift;
                case TokenKind.RightShiftEqual: return PythonOperator.RightShift;
                case TokenKind.PowerEqual: return PythonOperator.Power;
                default: return PythonOperator.None;
            }
        }

        private PythonOperator GetBinaryOperator(OperatorToken token) {
            switch (token.Kind) {
                case TokenKind.Add: return PythonOperator.Add;
                case TokenKind.Subtract: return PythonOperator.Subtract;
                case TokenKind.Multiply: return PythonOperator.Multiply;
                case TokenKind.MatMult: return PythonOperator.MatMult;
                case TokenKind.FloorDivide: return PythonOperator.FloorDivide;
                case TokenKind.TrueDivide: return PythonOperator.TrueDivide;
                case TokenKind.Mod: return PythonOperator.Mod;
                case TokenKind.BitwiseAnd: return PythonOperator.BitwiseAnd;
                case TokenKind.BitwiseOr: return PythonOperator.BitwiseOr;
                case TokenKind.ExclusiveOr: return PythonOperator.Xor;
                case TokenKind.LeftShift: return PythonOperator.LeftShift;
                case TokenKind.RightShift: return PythonOperator.RightShift;
                case TokenKind.Power: return PythonOperator.Power;
                default:
                    string message = string.Format(
                        System.Globalization.CultureInfo.InvariantCulture,
                        Resources.UnexpectedToken,
                        token.Kind);
                    Debug.Assert(false, message);
                    throw new ValueErrorException(message);
            }
        }

        // import_stmt: 'import' module ['as' name"] (',' module ['as' name])*
        // name: identifier
        private ImportStatement ParseImportStmt() {
            Eat(TokenKind.KeywordImport);
            var start = GetStart();

            List<ModuleName> l = new List<ModuleName>();
            List<string> las = new List<string>();
            if (PeekToken().Kind is TokenKind.NewLine
                or TokenKind.EndOfFile
                or TokenKind.Semicolon) {
                ReportSyntaxError(
                    "Expected one or more names after 'import'");
            }
            l.Add(ParseModuleName());
            las.Add(MaybeParseAsName());
            while (MaybeEat(TokenKind.Comma)) {
                l.Add(ParseModuleName());
                las.Add(MaybeParseAsName());
            }
            if (PeekToken(TokenKind.KeywordFrom)) {
                ReportSyntaxError(
                    "Did you mean to use 'from ... import ...' instead?");
            }
            for (int i = 0; i < l.Count; i++) {
                string boundName = las[i]
                    ?? l[i].Names[^1];
                if (boundName == "__debug__") {
                    ReportSyntaxError("cannot assign to __debug__");
                }
            }
            ModuleName[] names = l.ToArray();
            var asNames = las.ToArray();

            ImportStatement ret = new ImportStatement(names, asNames);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        // module: (identifier '.')* identifier
        private ModuleName ParseModuleName() {
            var start = GetStart();
            ModuleName ret = new ModuleName(ReadNames());
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        // relative_module: "."* module | "."+
        private ModuleName ParseRelativeModuleName() {
            var start = GetStart();

            int dotCount = 0;
            while (PeekToken(TokenKind.Constant) && PeekToken().Value == Ellipsis.Value) {
                dotCount += 3;
                NextToken();
            }
            while (MaybeEat(TokenKind.Dot)) {
                dotCount++;
            }

            string[] names = [];
            if (PeekToken() is NameToken) {
                names = ReadNames();
            }

            ModuleName ret;
            if (dotCount > 0) {
                ret = new RelativeModuleName(names, dotCount);
            } else {
                if (names.Length == 0) {
                    ReportSyntaxError("invalid syntax");
                }
                ret = new ModuleName(names);
            }

            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private string[] ReadNames() {
            List<string> l = new List<string>();
            l.Add(ReadName());
            while (MaybeEat(TokenKind.Dot)) {
                l.Add(ReadName());
            }
            return l.ToArray();
        }


        // 'from' relative_module 'import' identifier ['as' name] (',' identifier ['as' name]) *
        // 'from' relative_module 'import' '(' identifier ['as' name] (',' identifier ['as' name])* [','] ')'
        // 'from' module 'import' "*"
        private FromImportStatement ParseFromImportStmt() {
            Eat(TokenKind.KeywordFrom);
            var start = GetStart();
            ModuleName dname = ParseRelativeModuleName();

            if (PeekToken() is NameToken { Name: "lazy" }
                && PeekLookahead(1).Token.Kind
                    == TokenKind.KeywordImport) {
                if (dname is not RelativeModuleName relativeModule
                    || relativeModule.Names.Count > 0) {
                    ReportSyntaxError(
                        "use 'lazy from ... ' instead of 'from ... lazy import'");
                }
                NextToken();
            }

            Eat(TokenKind.KeywordImport);

            bool ateParen = MaybeEat(TokenKind.LeftParenthesis);

            string[] names;
            string[] asNames;
            bool fromFuture = false;

            if (ateParen && PeekToken(TokenKind.Multiply)) {
                Eat(TokenKind.Multiply);
                ReportSyntaxError("invalid syntax");
                names = (string[])FromImportStatement.Star;
                asNames = null;
            } else if (MaybeEat(TokenKind.Multiply)) {
                names = (string[])FromImportStatement.Star;
                asNames = null;
            } else {
                if (PeekToken().Kind is TokenKind.NewLine
                    or TokenKind.EndOfFile) {
                    ReportSyntaxError(
                        "Expected one or more names after 'import'");
                }
                List<string> l = new List<string>();
                List<string> las = new List<string>();

                ParseAsNameList(l, las, ateParen);
                names = l.ToArray();
                asNames = las.ToArray();
                for (int i = 0; i < names.Length; i++) {
                    string boundName = asNames[i] ?? names[i];
                    if (boundName == "__debug__") {
                        ReportSyntaxError("cannot assign to __debug__");
                    }
                }
            }

            // Process from __future__ statement

            if (dname.Names.Count == 1 && dname.Names[0] == "__future__") {
                if (!_fromFutureAllowed) {
                    ReportSyntaxError(Resources.MisplacedFuture);
                }
                if (names == FromImportStatement.Star) {
                    ReportSyntaxError(Resources.NoFutureStar);
                }
                fromFuture = true;
                foreach (string name in names) {
                    if (name == "division") {
                        // Ignored in Python 3
                    } else if (name == "with_statement") {
                        // Ignored in Python 2.7
                    } else if (name == "absolute_import") {
                        // Ignored in Python 3
                    } else if (name == "print_function") {
                        // Ignored in Python 3
                    } else if (name == "unicode_literals") {
                        // Ignored in Python 3
                    } else if (name == "generator_stop") {
                        // New in 3.5, mandatory in 3.7
                        _languageFeatures |= ModuleOptions.GeneratorStop;
                    } else if (name == "annotations") {
                        _languageFeatures |= ModuleOptions.FutureAnnotations;
                    } else if (name == "barry_as_FLUFL") {
                        _languageFeatures |= ModuleOptions.BarryAsBdfl;
                    } else if (name == "nested_scopes") {
                    } else if (name == "generators") {
                    } else {
                        string strName = name;
                        fromFuture = false;

                        if (strName != "braces") {
                            ReportSyntaxError(Resources.UnknownFutureFeature + strName);
                        } else {
                            // match CPython error message
                            ReportSyntaxError(Resources.NotAChance);
                        }
                    }
                }
            }

            if (ateParen) {
                Eat(TokenKind.RightParenthesis);
            }

            FromImportStatement ret = new FromImportStatement(dname, (string[])names, asNames, fromFuture);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        // import_as_name (',' import_as_name)*
        private void ParseAsNameList(
            List<string> l,
            List<string> las,
            bool allowTrailingComma) {
            l.Add(ReadName());
            las.Add(MaybeParseAsName());
            while (MaybeEat(TokenKind.Comma)) {
                if (PeekToken(TokenKind.RightParenthesis)) return;  // the list is allowed to end with a ,
                if (!allowTrailingComma
                    && PeekToken().Kind is TokenKind.NewLine
                        or TokenKind.EndOfFile
                        or TokenKind.Semicolon) {
                    ReportSyntaxError(
                        "trailing comma not allowed without surrounding parentheses");
                    return;
                }
                l.Add(ReadName());
                las.Add(MaybeParseAsName());
            }
        }

        //import_as_name: NAME [NAME NAME]
        //dotted_as_name: dotted_name [NAME NAME]
        private string MaybeParseAsName() {
            if (MaybeEat(TokenKind.KeywordAs)) {
                if (PeekToken(TokenKind.Name)
                    && PeekLookahead(1).Token.Kind
                        is not (TokenKind.Dot
                            or TokenKind.LeftBracket
                            or TokenKind.LeftParenthesis)) {
                    return ReadName();
                }
                int start = _lookahead.Span.Start;
                Expression target = ParseTest();
                string message = target switch {
                    MemberExpression
                        => "cannot use attribute as import target",
                    TupleExpression
                        => "cannot use tuple as import target",
                    ListExpression
                        => "cannot use list as import target",
                    CallExpression
                        => "cannot use function call as import target",
                    IndexExpression
                        => "cannot use subscript as import target",
                    ConstantExpression
                        => "cannot use literal as import target",
                    _ => "cannot use expression as import target",
                };
                ReportSyntaxError(
                    start,
                    target.EndIndex,
                    message);
            }
            return null;
        }

        //nonlocal_stmt: 'nonlocal' NAME (',' NAME)*
        private NonlocalStatement ParseNonLocalStmt() {
            Eat(TokenKind.KeywordNonlocal);
            var start = GetStart();
            var l = new List<string>();
            l.Add(ReadName());
            while (MaybeEat(TokenKind.Comma)) {
                l.Add(ReadName());
            }
            string[] names = l.ToArray();
            NonlocalStatement ret = new NonlocalStatement(names);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        //global_stmt: 'global' NAME (',' NAME)*
        private GlobalStatement ParseGlobalStmt() {
            Eat(TokenKind.KeywordGlobal);
            var start = GetStart();
            List<string> l = new List<string>();
            l.Add(ReadName());
            while (MaybeEat(TokenKind.Comma)) {
                l.Add(ReadName());
            }
            string[] names = l.ToArray();
            GlobalStatement ret = new GlobalStatement(names);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        //raise_stmt: 'raise' [test ['from' test]]
        private RaiseStatement ParseRaiseStmt() {
            Eat(TokenKind.KeywordRaise);
            var start = GetStart();
            Expression exception = null, cause = null;

            if (PeekToken(TokenKind.KeywordFrom)) {
                ReportSyntaxError(
                    "did you forget an expression between 'raise' and 'from'?");
            } else if (!NeverTestToken(PeekToken())) {
                exception = ParseTest();
                if (MaybeEat(TokenKind.KeywordFrom)) {
                    if (NeverTestToken(PeekToken())
                        || PeekToken(TokenKind.Colon)
                        || PeekToken(TokenKind.RightBracket)) {
                        ReportSyntaxError(
                            "did you forget an expression after 'from'?");
                    } else {
                        cause = ParseTest();
                    }
                }
            }
            RaiseStatement ret = new RaiseStatement(exception, cause);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        //assert_stmt: 'assert' expression [',' expression]
        private AssertStatement ParseAssertStmt() {
            Eat(TokenKind.KeywordAssert);
            var start = GetStart();
            Expression expr = ParseTest();
            ReportInvalidAssertTarget(expr);
            Expression message = null;
            if (MaybeEat(TokenKind.Comma)) {
                message = ParseTest();
                ReportInvalidAssertTarget(message);
            }
            AssertStatement ret = new AssertStatement(expr, message);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private void ReportInvalidAssertTarget(Expression expression) {
            if (PeekToken(TokenKind.Walrus)) {
                ReportSyntaxError(
                    "cannot use named expression without parentheses here");
                return;
            }
            if (!PeekToken(TokenKind.Assign)) {
                return;
            }
            string error = expression switch {
                NameExpression => "cannot assign to name",
                IndexExpression => "cannot assign to subscript",
                MemberExpression => "cannot assign to attribute",
                YieldExpression => "cannot assign to yield expression",
                ConstantExpression { Value: null }
                    => "cannot assign to None",
                ConstantExpression { Value: bool value }
                    => value
                        ? "cannot assign to True"
                        : "cannot assign to False",
                ConstantExpression => "cannot assign to literal",
                _ => expression.CheckAssign()
                    ?? $"cannot assign to {expression.NodeName}",
            };
            ReportSyntaxError(
                expression.StartIndex,
                expression.EndIndex,
                expression is YieldExpression
                    ? "cannot assign to yield expression here. Maybe you meant '==' instead of '='?"
                    : FormatAssignmentError(expression, error),
                ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
        }

        private string SetPrivatePrefix(string name) {
            string oldPrefix = _privatePrefix;

            _privatePrefix = GetPrivatePrefix(name);

            return oldPrefix;
        }

        internal static string GetPrivatePrefix(string name) {
            // Remove any leading underscores before saving the prefix
            if (name != null) {
                for (int i = 0; i < name.Length; i++) {
                    if (name[i] != '_') {
                        return name.Substring(i);
                    }
                }
            }
            // Name consists of '_'s only, no private prefix mapping
            return null;
        }

        private ErrorExpression Error() {
            var res = new ErrorExpression();
            res.SetLoc(_globalParent, GetStart(), GetEnd());
            return res;
        }

        private ExpressionStatement ErrorStmt() {
            return new ExpressionStatement(Error());
        }

        //classdef: 'class' NAME ['(' arglist ')'] ':' suite
        private ClassDefinition ParseClassDef() {
            Eat(TokenKind.KeywordClass);

            var start = GetStart();
            string name = ReadName();
            if (name == null) {
                // no name, assume there's no class.
                return new ClassDefinition(string.Empty, null, null, ErrorStmt());
            }
            CheckReservedBinding(name);

            IReadOnlyList<TypeParameterExpression> typeParameters =
                PeekToken(TokenKind.LeftBracket)
                    ? ParseTypeParameterList()
                    : Array.Empty<TypeParameterExpression>();

            List<Expression> bases = null;
            List<Keyword> keywords = null;
            if (MaybeEat(TokenKind.LeftParenthesis)) {
                IReadOnlyList<Node> args;
                if (typeParameters.Count > 0) {
                    _inTypeParameterExpression++;
                }
                try {
                    args = FinishArgumentList(
                        null,
                        allowGeneratorExpression: false);
                } finally {
                    if (typeParameters.Count > 0) {
                        _inTypeParameterExpression--;
                    }
                }
                SplitAndValidateArguments(args, out bases, out keywords);
                if (typeParameters.Count > 0
                    && bases is not null) {
                    ValidateGenericDefinitionBases(bases);
                }
            }
            if (PeekToken(TokenKind.BitwiseAnd)) {
                ReportSyntaxError("invalid syntax");
            }
            var mid = GetEnd();

            // Save private prefix
            string savedPrefix = SetPrivatePrefix(name);

            var ret = new ClassDefinition(
                name,
                bases,
                keywords,
                typeParameters: typeParameters);
            ret.QualName = GetQualifiedName(name);
            PushQualifiedScope(ret.QualName, isFunction: false);
            PushClass(ret);

            // Parse the class body
            Statement body = ParseClassOrFuncBody();

            ClassDefinition ret2 = PopClass();
            Debug.Assert(ret == ret2);
            PopQualifiedScope();

            // Restore the private prefix
            _privatePrefix = savedPrefix;

            ret.Body = body;
            ret.HeaderIndex = mid;
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        //  decorators ::=
        //      decorator+
        //  decorator ::=
        //      "@" dotted_name ["(" [argument_list [","]] ")"] NEWLINE
        private List<Expression> ParseDecorators() {
            List<Expression> decorators = new List<Expression>();

            while (MaybeEat(TokenKind.At)) {
                var start = GetStart();
                // Pyright: _parseDecorator parses a complete test expression,
                // including calls, conditionals and comprehension arguments.
                Expression decorator = ParseNamedExprTest();
                decorator.SetLoc(_globalParent, start, GetEnd());
                EatNewLine();

                decorators.Add(decorator);
            }

            return decorators;
        }

        // 'def' NAME parameters ['->' test] ':' suite

        //  decorated: decorators(classdef | funcdef | async_funcdef)
        // this gets called with "@" look-ahead
        private Statement ParseDecorated() {
            List<Expression> decorators = ParseDecorators();

            Statement res;

            if (PeekToken() == Tokens.KeywordDefToken) {
                FunctionDefinition fnc = ParseFuncDef();
                fnc.Decorators = decorators.ToArray();
                res = fnc;
            } else if (PeekToken() == Tokens.KeywordClassToken) {
                ClassDefinition cls = ParseClassDef();
                cls.Decorators = decorators.ToArray();
                res = cls;
            } else if (PeekToken() == Tokens.KeywordAsyncToken) {
                Eat(TokenKind.KeywordAsync);
                FunctionDefinition fnc = ParseFuncDef(asyncStart: GetStart());
                fnc.Decorators = decorators.ToArray();
                res = fnc;
            } else {
                res = new EmptyStatement();
                ReportSyntaxError(_lookahead);
            }

            return res;
        }

        // funcdef: [decorators] 'def' NAME parameters ':' suite
        // parameters: '(' [typedargslist] ')'
        // this gets called with "def" as the look-ahead; asyncStart is the start of the preceding 'async' keyword, if any
        private FunctionDefinition ParseFuncDef(int? asyncStart = null) {
            bool isAsync = asyncStart.HasValue;
            Eat(TokenKind.KeywordDef);
            var start = asyncStart ?? GetStart();   // like in CPython, an async function starts at its 'async' keyword
            string name = ReadName();
            CheckReservedBinding(name);

            IReadOnlyList<TypeParameterExpression> typeParameters =
                PeekToken(TokenKind.LeftBracket)
                    ? ParseTypeParameterList()
                    : Array.Empty<TypeParameterExpression>();

            if (!MaybeEat(TokenKind.LeftParenthesis)) {
                ReportSyntaxError("expected '('");
            }

            var lStart = GetStart();
            var lEnd = GetEnd();
            int grouping = _tokenizer.GroupingLevel;

            Parameter[] parameters = ParseParameterList(TokenKind.RightParenthesis, allowAnnotations: true);
            FunctionDefinition ret;
            if (parameters == null) {
                // error in parameters
                ret = new FunctionDefinition(
                    name,
                    Array.Empty<Parameter>(),
                    isAsync,
                    typeParameters);
                ret.SetLoc(_globalParent, start, lEnd);
                return ret;
            }

            Expression annotation = null;
            if (MaybeEat(TokenKind.ReturnAnnotation)) {
                annotation = ParseAnnotationExpression();
            }

            var rStart = GetStart();
            var rEnd = GetEnd();

            ret = new FunctionDefinition(
                name,
                parameters,
                isAsync,
                typeParameters);
            ret.QualName = GetQualifiedName(name);
            RecordFunctionClassDepth(ret);
            PushQualifiedScope(ret.QualName, isFunction: true);
            PushFunction(ret);

            Statement body = ParseClassOrFuncBody();
            FunctionDefinition ret2 = PopFunction();
            Debug.Assert(ret == ret2);
            PopQualifiedScope();

            ret.Body = body;
            ret.HeaderIndex = rEnd;
            ret.ReturnAnnotation = annotation;

            ParserSink?.MatchPair(
                new SourceSpan(_tokenizer.IndexToLocation(lStart), _tokenizer.IndexToLocation(lEnd)),
                new SourceSpan(_tokenizer.IndexToLocation(rStart), _tokenizer.IndexToLocation(rEnd)),
                grouping);

            ret.SetLoc(_globalParent, start, body.EndIndex);

            return ret;
        }

        private void CheckUniqueParameter(HashSet<string> names, string name) {
            if (names.Contains(name)) {
                _pendingDuplicateParameter ??= string.Format(
                    System.Globalization.CultureInfo.InvariantCulture,
                    Resources.DuplicateArgumentInFuncDef,
                    name);
            }
            names.Add(name);
        }

        // parameter_list ::=
        //     (defparameter ",")*
        //     ( "*" [parameter] ("," defparameter)* ["," "**" parameter]
        //         | "**" parameter
        //         | defparameter[","] )
        private Parameter[] ParseParameterList(TokenKind terminator, bool allowAnnotations) {
            _pendingDuplicateParameter = null;
            List<Parameter> pl = new List<Parameter>();
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            bool needDefault = false;
            bool readMultiply = false;
            bool readTrueDivide = false;
            bool hasKeywordOnlyParameter = false;
            // we want these to be the last two parameters
            Parameter listParameter = null;
            Parameter dictParameter = null;
            for (int position = 0; ; position++) {
                if (MaybeEat(terminator)) break;

                Parameter parameter;

                if (MaybeEat(TokenKind.Power)) {
                    dictParameter = ParseParameter(names, ParameterKind.Dictionary, allowAnnotations);
                    if (dictParameter == null) {
                        // no parameter name, syntax error
                        return null;
                    }
                    if (MaybeEat(TokenKind.Assign)) {
                        ReportSyntaxError(
                            "var-keyword parameter cannot have default value");
                        ParseTest();
                    }
                    if (MaybeEat(TokenKind.Comma)
                        && !PeekToken(terminator)) {
                        ReportSyntaxError(
                            "parameters cannot follow var-keyword parameter");
                        while (!PeekToken(terminator)
                            && !PeekToken(TokenKind.EndOfFile)) {
                            NextToken();
                        }
                    }
                    Eat(terminator);
                    break;
                }

                if (MaybeEat(TokenKind.TrueDivide)) { // accept syntax for positional-only parameters from Python 3.8
                    RequireFeatureVersion(
                        8,
                        "positional-only parameters");
                    if (position == 0) {
                        ReportSyntaxError(
                            "at least one parameter must precede /");
                    } else if (readTrueDivide) {
                        ReportSyntaxError("/ may appear only once");
                    } else if (readMultiply) {
                        ReportSyntaxError("/ must be ahead of *");
                    }

                    foreach (Parameter parameterToUpdate in pl) {
                        if (parameterToUpdate.Kind == ParameterKind.Normal) {
                            parameterToUpdate.MakePositionalOnly();
                        }
                    }
                    readTrueDivide = true;
                } else if (MaybeEat(TokenKind.Multiply)) {
                    if (readMultiply) {
                        ReportSyntaxError("* may appear only once");
                        return null;
                    }

                    if (PeekToken(TokenKind.Comma)
                        || PeekToken(terminator)) {
                        // "*"
                    } else {
                        listParameter = ParseParameter(names, ParameterKind.List, allowAnnotations);
                        if (listParameter == null) {
                            // no parameter name, syntax error
                            return null;
                        }
                        if (MaybeEat(TokenKind.Assign)) {
                            ReportSyntaxError(
                                listParameter.Annotation is StarredExpression
                                    ? "invalid syntax"
                                    : "var-positional parameter cannot have default value");
                            ParseTest();
                        }
                    }

                    readMultiply = true;
                } else {
                    // If a parameter has a default value, all following parameters up until the "*" must also have a default value
                    if (readMultiply) {
                        bool dontCare = false;
                        parameter = ParseDefParameter(names, ParameterKind.KeywordOnly, allowAnnotations, ref dontCare);
                        hasKeywordOnlyParameter = true;
                    } else {
                        parameter = ParseDefParameter(names, ParameterKind.Normal, allowAnnotations, ref needDefault);
                    }
                    if (parameter == null) {
                        // no parameter, syntax error
                        return null;
                    }

                    pl.Add(parameter);
                }

                if (!MaybeEat(TokenKind.Comma)) {
                    if (readTrueDivide
                        && PeekToken(TokenKind.Multiply)) {
                        ReportSyntaxError(
                            "expected comma between / and *");
                    }
                    Eat(terminator);
                    break;
                }
            }

            if (readMultiply
                && listParameter == null
                && !hasKeywordOnlyParameter) {
                ReportSyntaxError(
                    "named parameters must follow bare *");
            }

            if (listParameter != null) pl.Add(listParameter);
            if (dictParameter != null) pl.Add(dictParameter);

            if (_errorCode == 0
                && _pendingDuplicateParameter is not null) {
                ReportSyntaxError(_pendingDuplicateParameter);
            }
            _pendingDuplicateParameter = null;

            return pl.ToArray();
        }

        // defparameter ::=
        //     parameter ["=" expression]
        private Parameter ParseDefParameter(HashSet<string> names, ParameterKind parameterKind, bool allowAnnotations, ref bool needDefault) {
            Parameter parameter = ParseParameter(names, parameterKind, allowAnnotations);
            if (parameter != null) {
                if (MaybeEat(TokenKind.Assign)) {
                    needDefault = true;
                    if (NeverTestToken(PeekToken())) {
                        ReportSyntaxError("expected default value expression");
                    }
                    parameter.DefaultValue = ParseTest();
                    RejectUnparenthesizedNamedExpression();
                } else if (needDefault) {
                    ReportSyntaxError(
                        "parameter without a default follows parameter with a default");
                }
            }
            return parameter;
        }

        // parameter ::=
        //     identifier [":" expression]
        private Parameter ParseParameter(HashSet<string> names, ParameterKind parameterKind, bool allowAnnotations) {
            if (!PeekToken(TokenKind.Name)) {
                if (PeekToken(TokenKind.LeftParenthesis)) {
                    ReportSyntaxError(
                        allowAnnotations
                            ? "Function parameters cannot be parenthesized"
                            : "Lambda expression parameters cannot be parenthesized");
                } else {
                    ReportSyntaxError(_lookahead);
                }
                return null;
            }

            Token t = NextToken();
            string name = FixName((string)t.Value);
            CheckReservedBinding(name);
            Parameter parameter = new Parameter(name, parameterKind);
            CompleteParameterName(
                parameter,
                name,
                names,
                parameterKind);

            // expression
            if (allowAnnotations && MaybeEat(TokenKind.Colon)) {
                parameter.Annotation = ParseAnnotationExpression();
                RejectUnparenthesizedNamedExpression();
                if (parameter.Annotation is StarredExpression
                    && parameterKind != ParameterKind.List) {
                    ReportSyntaxError(
                        parameter.Annotation.StartIndex,
                        parameter.Annotation.EndIndex,
                        "invalid syntax");
                }
            }

            return parameter;
        }

        private Expression ParseAnnotationExpression() {
            // Pyright: _parseTypeAnnotation(allowUnpack = true).
            if (!MaybeEat(TokenKind.Multiply)) {
                return ParseInAnnotationScope(() => DeferAnnotation(ParseTest()));
            }

            int start = GetStart();
            var starred = new StarredExpression(
                ParseInAnnotationScope(ParseTest));
            starred.SetLoc(_globalParent, start, GetEnd());
            return DeferAnnotation(starred);
        }

        private void RejectUnparenthesizedNamedExpression() {
            if (PeekToken(TokenKind.Walrus)) {
                ReportSyntaxError("invalid syntax");
            }
        }

        private void CompleteParameterName(
            Node node,
            string name,
            HashSet<string> names,
            ParameterKind parameterKind) {
            ParserSink?.StartName(GetSourceSpan(), name);
            CheckUniqueParameter(names, name);
            node.SetLoc(_globalParent, GetStart(), GetEnd());
        }

        // lambdef_nocond: 'lambda' [varargslist] ':' test_nocond
        private Expression FinishLambdefNoCond() {
            FunctionDefinition func = ParseLambdaHelperStart(null);
            Expression expr = ParseTestNoCond();
            return ParseLambdaHelperEnd(func, expr);
        }

        // lambdef: 'lambda' [varargslist] ':' test
        private Expression FinishLambdef() {
            FunctionDefinition func = ParseLambdaHelperStart(null);
            Expression expr = ParseTest();
            return ParseLambdaHelperEnd(func, expr);
        }

        // Helpers for parsing lambda expressions.
        // Usage
        //   FunctionDefinition f = ParseLambdaHelperStart(string);
        //   Expression expr = ParseXYZ();
        //   return ParseLambdaHelperEnd(f, expr);
        private FunctionDefinition ParseLambdaHelperStart(string name) {
            var start = GetStart();
            Parameter[] parameters = ParseParameterList(TokenKind.Colon, allowAnnotations: false);
            var mid = GetEnd();

            FunctionDefinition func = new FunctionDefinition(name, parameters ?? Array.Empty<Parameter>()); // new Parameter[0] for error handling of incomplete lambda
            func.QualName = GetQualifiedName(func.Name);
            func.HeaderIndex = mid;
            func.StartIndex = start;
            RecordFunctionClassDepth(func);

            // Push the lambda function on the stack so that it's available for any yield expressions to mark it as a generator.
            PushQualifiedScope(func.QualName, isFunction: true);
            PushFunction(func);

            return func;
        }

        private Expression ParseLambdaHelperEnd(FunctionDefinition func, Expression expr) {
            // Pep 342 in Python 2.5 allows Yield Expressions, which can occur inside a Lambda body.
            // In this case, the lambda is a generator and will yield it's final result instead of just return it.
            Statement body;
            if (func.IsGenerator) {
                YieldExpression y = new YieldExpression(expr);
                y.SetLoc(_globalParent, expr.IndexSpan);
                body = new ExpressionStatement(y);
            } else {
                body = new ReturnStatement(expr);
            }
            body.SetLoc(_globalParent, expr.StartIndex, expr.EndIndex);

            FunctionDefinition func2 = PopFunction();
            System.Diagnostics.Debug.Assert(func == func2);
            PopQualifiedScope();

            func.Body = body;
            func.EndIndex = GetEnd();

            LambdaExpression ret = new LambdaExpression(func);
            func.SetLoc(_globalParent, func.IndexSpan);
            ret.SetLoc(_globalParent, func.IndexSpan);
            return ret;
        }

        //while_stmt: 'while' expression ':' suite ['else' ':' suite]
        private WhileStatement ParseWhileStmt() {
            Eat(TokenKind.KeywordWhile);
            var start = GetStart();
            Expression expr = ParseNamedExprTest();
            ReportUnexpectedConditionAssignment(expr);
            var mid = GetEnd();
            Statement body = ParseLoopSuite();
            Statement else_ = null;
            TryReportMisspelledKeyword();
            if (MaybeEat(TokenKind.KeywordElse)) {
                else_ = ParseSuite();
            }
            WhileStatement ret = new WhileStatement(expr, body, else_);
            ret.SetLoc(_globalParent, start, mid, GetEnd());
            return ret;
        }

        private readonly struct WithItem {
            public readonly int Start;
            public readonly Expression ContextManager;
            public readonly Expression Variable;

            public WithItem(int start, Expression contextManager, Expression variable) {
                Start = start;
                ContextManager = contextManager;
                Variable = variable;
            }
        }

        //with_stmt: 'with' with_item (',' with_item)* ':' suite
        //with_item: test ['as' expr]
        private WithStatement ParseWithStmt() {
            var withStart = _lookahead.Span.Start;
            Eat(TokenKind.KeywordWith);

            List<WithItem> items = ParseWithItems(out bool parenthesized);
            WithItem withItem = items[0];
            if (!PeekToken(TokenKind.Colon)
                && PeekToken() is NameToken) {
                ReportSyntaxError(
                    "invalid syntax. Did you mean 'and'?");
            }

            var header = GetEnd();
            Statement body = ParseSuite();
            for (int i = items.Count - 1; i >= 1; i--) {
                var curItem = items[i];
                var innerWith = new WithStatement(curItem.ContextManager, curItem.Variable, body);
                innerWith.IsParenthesizedItemGroup = parenthesized;
                innerWith.HeaderIndex = header;
                innerWith.SetLoc(_globalParent, withStart, GetEnd());
                body = innerWith;
                header = GetEnd();
            }

            WithStatement ret = new WithStatement(withItem.ContextManager, withItem.Variable, body);
            ret.IsParenthesizedItemGroup = parenthesized;
            ret.HeaderIndex = header;
            ret.SetLoc(_globalParent, withStart, GetEnd());
            return ret;
        }

        private List<WithItem> ParseWithItems(out bool parenthesized) {
            parenthesized = MaybeEat(TokenKind.LeftParenthesis);
            while (MaybeEat(TokenKind.NLToken)) {
            }

            List<WithItem> items = new List<WithItem> {
                ParseWithItem()
            };
            while (true) {
                while (MaybeEat(TokenKind.NLToken)) {
                }
                if (parenthesized && PeekToken(TokenKind.RightParenthesis)) {
                    break;
                }
                if (!MaybeEat(TokenKind.Comma)) {
                    break;
                }
                while (MaybeEat(TokenKind.NLToken)) {
                }
                if (parenthesized && PeekToken(TokenKind.RightParenthesis)) {
                    break;
                }
                if (!parenthesized && PeekToken(TokenKind.Colon)) {
                    ReportSyntaxError(
                        "the last 'with' item has a trailing comma");
                    break;
                }
                items.Add(ParseWithItem());
            }

            if (parenthesized) {
                Eat(TokenKind.RightParenthesis);
                if (items.Count == 1 && items[0].Variable == null) {
                    // In "with (base / name).open() as f" the parentheses group
                    // the receiver, not the complete list of context managers.
                    WithItem item = items[0];
                    Expression manager = AddTrailers(item.ContextManager);
                    if (manager != item.ContextManager) parenthesized = false;
                    Expression variable = null;
                    if (MaybeEat(TokenKind.KeywordAs)) {
                        variable = ParseTest();
                        ValidateAssignmentTarget(variable);
                    }
                    items[0] = new WithItem(item.Start, manager, variable);
                }
            }
            return items;
        }

        private WithItem ParseWithItem() {
            var start = GetStart();
            Expression contextManager = ParseTest();
            Expression var = null;
            if (MaybeEat(TokenKind.KeywordAs)) {
                var = ParseTest();
                ValidateAssignmentTarget(var);
            }

            return new WithItem(start, contextManager, var);
        }

        // async_stmt: 'async' (funcdef | with_stmt | for_stmt)
        private Statement ParseAsyncStmt(bool onlyAllowDef = false) {
            Eat(TokenKind.KeywordAsync);
            var start = GetStart();

            switch (PeekToken().Kind) {
                case TokenKind.KeywordDef:
                    return ParseFuncDef(asyncStart: start);
                case TokenKind.KeywordWith:
                    if (onlyAllowDef) goto default;
                    return ParseAsyncWithStmt(start);
                case TokenKind.KeywordFor:
                    if (onlyAllowDef) goto default;
                    return ParseAsyncForStmt(start);
                default:
                    ReportSyntaxError("invalid syntax");
                    return null;
            }
        }

        private AsyncWithStatement ParseAsyncWithStmt(int asyncStart) {
            FunctionDefinition current = CurrentFunction;
            bool invalidAsyncContext = !CanAwaitHere(current);

            int withStart = _lookahead.Span.Start;
            Eat(TokenKind.KeywordWith);

            List<WithItem> items = ParseWithItems(out bool parenthesized);
            WithItem withItem = items[0];

            var header = GetEnd();
            Statement body = ParseSuite();
            for (int i = items.Count - 1; i >= 1; i--) {
                var curItem = items[i];
                var innerWith = new AsyncWithStatement(curItem.ContextManager, curItem.Variable, body);
                innerWith.IsParenthesizedItemGroup = parenthesized;
                innerWith.HeaderIndex = header;
                innerWith.SetLoc(_globalParent, withStart, GetEnd());
                body = innerWith;
                header = GetEnd();
            }

            AsyncWithStatement ret = new AsyncWithStatement(withItem.ContextManager, withItem.Variable, body);
            ret.IsParenthesizedItemGroup = parenthesized;
            ret.HeaderIndex = header;
            ret.SetLoc(_globalParent, withStart, GetEnd());
            if (invalidAsyncContext && _errorCode == 0) {
                ReportSyntaxError(
                    "'async with' outside async function");
            }
            return ret;
        }

        private AsyncForStatement ParseAsyncForStmt(int asyncStart) {
            FunctionDefinition current = CurrentFunction;
            bool invalidAsyncContext = !CanAwaitHere(current);

            Eat(TokenKind.KeywordFor);
            var start = GetStart();

            bool trailingComma;
            List<Expression> l = ParseExprList(out trailingComma);

            Expression lhs = MakeTupleOrExpr(l, trailingComma);
            ValidateAssignmentTarget(lhs);
            if (!PeekToken(TokenKind.KeywordIn)) {
                TryReportMisspelledKeyword();
            }
            Eat(TokenKind.KeywordIn);
            Expression list = ParseStarredTestList();
            var header = GetEnd();
            Statement body = ParseLoopSuite();
            Statement else_ = null;
            TryReportMisspelledKeyword();
            if (MaybeEat(TokenKind.KeywordElse)) {
                else_ = ParseSuite();
            }
            AsyncForStatement ret = new AsyncForStatement(lhs, list, body, else_);
            ret.HeaderIndex = header;
            ret.SetLoc(_globalParent, asyncStart, GetEnd());
            if (invalidAsyncContext && _errorCode == 0) {
                ReportSyntaxError(
                    "'async for' outside async function");
            }
            return ret;
        }

        // for_stmt: 'for' exprlist 'in' testlist ':' suite ['else' ':' suite]
        private ForStatement ParseForStmt() {
            Eat(TokenKind.KeywordFor);
            var start = GetStart();

            bool trailingComma;
            List<Expression> l = ParseExprList(out trailingComma);

            // expr list is something like:
            //  ()
            //  a
            //  a,b
            //  a,b,c
            // we either want just () or a or we want (a,b) and (a,b,c)
            // so we can do tupleExpr.EmitSet() or loneExpr.EmitSet()

            Expression lhs = MakeTupleOrExpr(l, trailingComma);
            ValidateAssignmentTarget(lhs);
            if (!PeekToken(TokenKind.KeywordIn)) {
                TryReportMisspelledKeyword();
            }
            Eat(TokenKind.KeywordIn);
            Expression list = ParseStarredTestList();
            var header = GetEnd();
            Statement body = ParseLoopSuite();
            Statement else_ = null;
            TryReportMisspelledKeyword();
            if (MaybeEat(TokenKind.KeywordElse)) {
                else_ = ParseSuite();
            }
            ForStatement ret = new ForStatement(lhs, list, body, else_);
            ret.HeaderIndex = header;
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private Statement ParseLoopSuite() {
            Statement body;
            bool inLoop = _inLoop, inFinallyLoop = _inFinallyLoop;
            try {
                _inLoop = true;
                _inFinallyLoop = _inFinally;
                body = ParseSuite();
            } finally {
                _inLoop = inLoop;
                _inFinallyLoop = inFinallyLoop;
            }
            return body;
        }

        private Statement ParseClassOrFuncBody() {
            Statement body;
            bool inLoop = _inLoop,
                 inFinally = _inFinally,
                 inFinallyLoop = _inFinallyLoop;
            try {
                _inLoop = false;
                _inFinally = false;
                _inFinallyLoop = false;
                body = ParseSuite();
            } finally {
                _inLoop = inLoop;
                _inFinally = inFinally;
                _inFinallyLoop = inFinallyLoop;
            }
            return body;
        }

        // if_stmt: 'if' expression ':' suite ('elif' expression ':' suite)* ['else' ':' suite]
        private IfStatement ParseIfStmt() {
            Eat(TokenKind.KeywordIf);
            var start = GetStart();
            List<IfStatementTest> l = new List<IfStatementTest>();
            l.Add(ParseIfStmtTest());

            while (MaybeEat(TokenKind.KeywordElseIf)) {
                l.Add(ParseIfStmtTest());
            }

            Statement else_ = null;
            TryReportMisspelledKeyword();
            if (MaybeEat(TokenKind.KeywordElse)) {
                else_ = ParseSuite();
                if (PeekToken(TokenKind.KeywordElseIf)) {
                    ReportSyntaxError(
                        "'elif' block follows an 'else' block");
                }
            }

            IfStatementTest[] tests = l.ToArray();
            IfStatement ret = new IfStatement(tests, else_);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private Expression ParseNamedExprTest() {
            Expression expr = ParseTest();
            if (MaybeEat(TokenKind.Walrus)) {
                RequireFeatureVersion(
                    8,
                    "assignment expressions");
                if (expr is not NameExpression name) {
                    string targetName = expr switch {
                        ConstantExpression { Value: bool value }
                            => value ? "True" : "False",
                        ConstantExpression { Value: null }
                            => "None",
                        _ => expr.NodeName,
                    };
                    ReportSyntaxError(expr.StartIndex, expr.EndIndex, $"cannot use assignment expressions with {targetName}", ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
                    ParseTest();
                    return new ErrorExpression();
                }
                CheckReservedBinding(name.Name);
                Expression namedExpressionValue = ParseTest();
                NamedExpression ret = new(name, namedExpressionValue);
                ret.SetLoc(_globalParent, expr.StartIndex, ret.Value.EndIndex);
                _hasNamedExpressions = true;
                if (PeekToken(TokenKind.Walrus)) {
                    ReportSyntaxError("invalid syntax");
                }
                return ret;
            }
            return expr;
        }

        private IfStatementTest ParseIfStmtTest() {
            var start = GetStart();
            Expression expr = ParseNamedExprTest();
            ReportUnexpectedConditionAssignment(expr);
            var header = GetEnd();
            Statement suite = ParseSuite();
            IfStatementTest ret = new IfStatementTest(expr, suite);
            ret.SetLoc(_globalParent, start, suite.EndIndex);
            ret.HeaderIndex = header;
            return ret;
        }

        //try_stmt: ('try' ':' suite (except_clause ':' suite)+
        //    ['else' ':' suite] | 'try' ':' suite 'finally' ':' suite)
        //# NB compile.c makes sure that the default except clause is last

        // Python 2.5 grammar
        //try_stmt: 'try' ':' suite
        //          (
        //            (except_clause ':' suite)+
        //            ['else' ':' suite]
        //            ['finally' ':' suite]
        //          |
        //            'finally' : suite
        //          )


        private Statement ParseTryStatement() {
            Eat(TokenKind.KeywordTry);
            var start = GetStart();
            var mid = GetEnd();
            Statement body = ParseTrySuite();
            Statement finallySuite = null;
            Statement elseSuite = null;
            Statement ret;
            int end;

            // If this function has a try block, then it can set the current exception.
            FunctionDefinition current = CurrentFunction;
            if (current != null) {
                current.CanSetSysExcInfo = true;
            }

            if (!PeekToken(TokenKind.KeywordFinally)
                && !PeekToken(TokenKind.KeywordExcept)) {
                ReportSyntaxError(
                    "expected 'except' or 'finally' block");
                TryStatement incomplete = new(
                    body,
                    Array.Empty<TryStatementHandler>(),
                    null,
                    null);
                incomplete.HeaderIndex = mid;
                incomplete.SetLoc(
                    _globalParent,
                    start,
                    body.EndIndex);
                return incomplete;
            }

            if (MaybeEat(TokenKind.KeywordFinally)) {
                finallySuite = ParseFinallySuite(finallySuite);
                end = finallySuite.EndIndex;
                TryStatement tfs = new TryStatement(body, null, elseSuite, finallySuite);
                tfs.HeaderIndex = mid;
                ret = tfs;
            } else {
                List<TryStatementHandler> handlers = new List<TryStatementHandler>();
                TryStatementHandler dh = null;
                bool? isStar = null;
                do {
                    TryStatementHandler handler = ParseTryStmtHandler();
                    end = handler.EndIndex;
                    handlers.Add(handler);

                    if (isStar is null) {
                        isStar = handler.IsStar;
                    } else if (isStar != handler.IsStar) {
                        ReportSyntaxError(
                            handler.StartIndex,
                            handler.StartIndex
                                + (handler.IsStar ? 7 : 6),
                            "cannot have both 'except' and 'except*' on the same 'try'");
                    }

                    if (dh != null) {
                        ReportSyntaxError(dh.StartIndex, dh.EndIndex, "default 'except' must be last");
                    }
                    if (handler.Test == null) {
                        dh = handler;
                    }
                } while (PeekToken().Kind == TokenKind.KeywordExcept);

                if (MaybeEat(TokenKind.KeywordElse)) {
                    elseSuite = ParseSuite();
                    end = elseSuite.EndIndex;
                }

                if (MaybeEat(TokenKind.KeywordFinally)) {
                    // If this function has an except block, then it can set the current exception.
                    finallySuite = ParseFinallySuite(finallySuite);
                    end = finallySuite.EndIndex;
                }

                TryStatement ts = new TryStatement(body, handlers.ToArray(), elseSuite, finallySuite);
                ts.HeaderIndex = mid;
                ret = ts;
            }
            ret.SetLoc(_globalParent, start, end);
            return ret;
        }

        private Statement ParseFinallySuite(Statement finallySuite) {
            MarkFunctionContainsFinally();
            bool inFinally = _inFinally, inFinallyLoop = _inFinallyLoop;
            try {
                _inFinally = true;
                _inFinallyLoop = false;
                finallySuite = ParseSuite();
            } finally {
                _inFinally = inFinally;
                _inFinallyLoop = inFinallyLoop;
            }
            return finallySuite;
        }

        private Statement ParseTrySuite() {
            _inTryExcept++;
            try {
                return ParseSuite();
            } finally {
                _inTryExcept--;
            }
        }

        private void MarkFunctionContainsFinally() {
            FunctionDefinition current = CurrentFunction;
            if (current != null) {
                current.ContainsTryFinally = true;
            }
        }

        // except_clause: 'except' [expression ['as' identifier]]
        private TryStatementHandler ParseTryStmtHandler() {
            var start = _lookahead.Span.Start;
            Eat(TokenKind.KeywordExcept);
            bool isStar = MaybeEat(TokenKind.Multiply);
            if (isStar) {
                RequireFeatureVersion(
                    11,
                    "exception groups");
            }

            Expression test = null, target = null;
            bool multipleExceptions = false;
            if (PeekToken().Kind != TokenKind.Colon
                && !NeverTestToken(PeekToken())) {
                test = ParseTest();
                if (MaybeEat(TokenKind.Comma)) {
                    multipleExceptions = true;
                    RequireFeatureVersion(
                        14,
                        "unparenthesized exception groups");
                    List<Expression> exceptions = new List<Expression> { test };
                    do {
                        exceptions.Add(ParseTest());
                    } while (MaybeEat(TokenKind.Comma));
                    test = MakeTupleOrExpr(exceptions, false);
                }
                if (MaybeEat(TokenKind.KeywordAs)) {
                    target = ParseTest();
                    if (multipleExceptions) {
                        ReportSyntaxError(
                            target.StartIndex,
                            target.EndIndex,
                            "multiple exception types must be parenthesized when using 'as'");
                    } else if (target is not NameExpression) {
                        string typeName = target switch {
                            MemberExpression => "attribute",
                            IndexExpression => "subscript",
                            TupleExpression => "tuple",
                            ListExpression => "list",
                            CallExpression => "function call",
                            ConstantExpression => "literal",
                            _ => "expression",
                        };
                        ReportSyntaxError(
                            target.StartIndex,
                            target.EndIndex,
                            isStar
                                ? $"cannot use except* statement with {typeName}"
                                : $"cannot use except statement with {typeName}");
                    } else {
                        CheckReservedBinding(
                            ((NameExpression)target).Name);
                    }
                }
            }
            if (isStar && test is null) {
                ReportSyntaxError(
                    "expected one or more exception types");
            }
            var mid = GetEnd();
            Statement body = ParseTrySuite();
            TryStatementHandler ret = new TryStatementHandler(test, target, body, isStar);
            ret.HeaderIndex = mid;
            ret.SetLoc(_globalParent, start, body.EndIndex);
            return ret;
        }

        //suite: simple_stmt NEWLINE | Newline INDENT stmt+ DEDENT
        private Statement ParseSuite() {
            int headerLine = _tokenizer.IndexToLocation(
                _lookahead.Span.Start).Line;
            if (!PeekToken(TokenKind.Colon)) {
                ReportSyntaxError("expected ':'");
                return ErrorStmt();
            }
            NextToken();

            TokenWithSpan cur = _lookahead;
            List<Statement> l = new List<Statement>();

            if (PeekToken().Kind == TokenKind.EndOfFile) {
                ReportSyntaxError(
                    cur.Span.Start,
                    cur.Span.End,
                    BuildExpectedIndentationMessage(headerLine),
                    ErrorCodes.IndentationError
                        | ErrorCodes.IncompleteStatement);
                return ErrorStmt();
            }

            // we only read a real NewLine here because we need to adjust error reporting
            // for the interpreter.
            if (MaybeEat(TokenKind.NewLine)) {
                CheckSuiteEofError(cur, headerLine);

                // for error reporting we track the NL tokens and report the error on
                // the last one.  This matches CPython.
                cur = _lookahead;
                while (PeekToken(TokenKind.NLToken)) {
                    cur = _lookahead;
                    NextToken();
                }

                if (!MaybeEat(TokenKind.Indent)) {
                    // no indent?  report the indentation error.
                    ReportSyntaxError(
                        cur.Span.Start,
                        cur.Span.End,
                        BuildExpectedIndentationMessage(headerLine),
                        ErrorCodes.IndentationError
                            | ErrorCodes.IncompleteStatement);
                    return ErrorStmt();
                }

                while (true) {
                    Statement s = ParseStmt();

                    l.Add(s);

                    if (MaybeEat(TokenKind.Dedent)) break;
                    if (PeekToken().Kind == TokenKind.EndOfFile) {
                        // don't report an induced error
                        if (_errorCode == 0) ReportSyntaxError("unexpected end of file");
                        break; // error handling
                    }
                }

                Statement[] stmts = l.ToArray();
                SuiteStatement ret = new SuiteStatement(stmts);
                ret.SetLoc(_globalParent, stmts[0].StartIndex, stmts[stmts.Length - 1].EndIndex);
                return ret;
            } else {
                //  simple_stmt NEWLINE
                //  ParseSimpleStmt takes care of the NEWLINE
                return ParseSimpleStmt();
            }
        }

        private void CheckSuiteEofError(TokenWithSpan cur, int headerLine) {
            if (MaybeEat(TokenKind.EndOfFile)) {
                // for interactive parsing we allow the user to continue in this case
                ReportSyntaxError(
                    cur.Span.Start,
                    cur.Span.End,
                    BuildExpectedIndentationMessage(headerLine),
                    ErrorCodes.IndentationError
                        | ErrorCodes.IncompleteStatement);
            }
        }

        // test_nocond: or_test | lambdef_nocond
        private Expression ParseTestNoCond() {
            if (MaybeEat(TokenKind.KeywordLambda)) {
                return FinishLambdefNoCond();
            }
            return ParseOrTest();
        }

        // test: or_test ['if' or_test 'else' test] | lambdef
        private Expression ParseTest() {
            if (MaybeEat(TokenKind.KeywordLambda)) {
                return FinishLambdef();
            }

            Expression ret = ParseOrTest();
            if (MaybeEat(TokenKind.KeywordIf)) {
                var start = ret.StartIndex;
                ret = ParseConditionalTest(ret);
                ret.SetLoc(_globalParent, start, GetEnd());
            }

            return ret;
        }

        // or_test: and_test ('or' and_test)*
        private Expression ParseOrTest() {
            Expression ret = ParseAndTest();
            while (MaybeEat(TokenKind.KeywordOr)) {
                var start = ret.StartIndex;
                ret = new OrExpression(ret, ParseAndTest());
                ret.SetLoc(_globalParent, start, GetEnd());
            }
            return ret;
        }

        private Expression ParseConditionalTest(Expression trueExpr) {
            Expression expr = ParseOrTest();
            if (!MaybeEat(TokenKind.KeywordElse)) {
                ReportSyntaxError(
                    PeekToken(TokenKind.Colon)
                        ? "invalid syntax"
                        : "expected 'else' after 'if' expression");
                return trueExpr;
            }
            bool previous = _parsingConditionalElse;
            Expression falseExpr;
            try {
                _parsingConditionalElse = true;
                falseExpr = ParseTest();
            } finally {
                _parsingConditionalElse = previous;
            }
            return new ConditionalExpression(expr, trueExpr, falseExpr);
        }

        // and_test: not_test ('and' not_test)*
        private Expression ParseAndTest() {
            Expression ret = ParseNotTest();
            while (MaybeEat(TokenKind.KeywordAnd)) {
                var start = ret.StartIndex;
                ret = new AndExpression(ret, ParseAndTest());
                ret.SetLoc(_globalParent, start, GetEnd());
            }
            return ret;
        }

        // not_test: 'not' not_test | comparison
        private Expression ParseNotTest() {
            if (MaybeEat(TokenKind.KeywordNot)) {
                var start = GetStart();
                Expression ret = new UnaryExpression(PythonOperator.Not, ParseNotTest());
                ret.SetLoc(_globalParent, start, GetEnd());
                return ret;
            } else {
                return ParseComparison();
            }
        }

        // comparison: expr (comp_op expr)*
        // comp_op: '<'|'>'|'=='|'>='|'<='|'!='|'in'|'not' 'in'|'is'|'is' 'not'
        private Expression ParseComparison() {
            Expression ret = ParseExpr();
            while (true) {
                PythonOperator op;
                if (PeekToken(TokenKind.LessThan)
                    && PeekLookahead(1).Token.Kind
                        == TokenKind.GreaterThan) {
                    int start = _lookahead.Span.Start;
                    NextToken();
                    int end = _lookahead.Span.End;
                    NextToken();
                    if ((_languageFeatures
                            & ModuleOptions.BarryAsBdfl) == 0) {
                        ReportSyntaxError(
                            start,
                            end,
                            "Maybe you meant '!=' instead of '<>'?");
                    }
                    op = PythonOperator.NotEqual;
                } else if (PeekToken(TokenKind.NotEquals)
                    && (_languageFeatures
                        & ModuleOptions.BarryAsBdfl) != 0) {
                    ReportSyntaxError(
                        "with Barry as BDFL, use '<>' instead of '!='");
                    NextToken();
                    op = PythonOperator.NotEqual;
                } else {
                    switch (PeekToken().Kind) {
                        case TokenKind.LessThan: NextToken(); op = PythonOperator.LessThan; break;
                        case TokenKind.LessThanOrEqual: NextToken(); op = PythonOperator.LessThanOrEqual; break;
                        case TokenKind.GreaterThan: NextToken(); op = PythonOperator.GreaterThan; break;
                        case TokenKind.GreaterThanOrEqual: NextToken(); op = PythonOperator.GreaterThanOrEqual; break;
                        case TokenKind.Equals: NextToken(); op = PythonOperator.Equal; break;
                        case TokenKind.NotEquals: NextToken(); op = PythonOperator.NotEqual; break;

                        case TokenKind.KeywordIn: NextToken(); op = PythonOperator.In; break;
                        case TokenKind.KeywordNot: NextToken(); Eat(TokenKind.KeywordIn); op = PythonOperator.NotIn; break;

                        case TokenKind.KeywordIs:
                            NextToken();
                            if (MaybeEat(TokenKind.KeywordNot)) {
                                op = PythonOperator.IsNot;
                            } else {
                                op = PythonOperator.Is;
                            }
                            break;
                        default:
                            return ret;
                    }
                }
                Expression rhs = ParseComparison();
                BinaryExpression be = new BinaryExpression(op, ret, rhs);
                be.SetLoc(_globalParent, ret.StartIndex, GetEnd());
                ret = be;
            }
        }

        // expr: xor_expr ('|' xor_expr)*
        // xor_expr: and_expr ('^' and_expr)*
        // and_expr: shift_expr ('&' shift_expr)*
        // shift_expr: arith_expr (('<<'|'>>') arith_expr)*
        // arith_expr: term (('+'|'-') term)*
        // term: factor (('*'|'/'|'%'|'//') factor)*
        private Expression ParseExpr(int precedence = 0) {
            Expression ret = ParseFactor();
            while (true) {
                Token t = PeekToken();
                if (!(t is OperatorToken ot)) return ret;

                int prec = ot.Precedence;
                if (prec >= precedence) {
                    NextToken();
                    Expression right = ParseExpr(prec + 1);
                    var start = ret.StartIndex;
                    ret = new BinaryExpression(GetBinaryOperator(ot), ret, right);
                    ret.SetLoc(_globalParent, start, GetEnd());
                } else {
                    return ret;
                }
            }
        }

        // factor: ('+'|'-'|'~') factor | power
        private Expression ParseFactor() {
            var operators = new List<PythonOperator>();
            var starts = new List<int>();
            while (true) {
                int start = _lookahead.Span.Start;
                PythonOperator unaryOperator;
                switch (PeekToken().Kind) {
                    case TokenKind.Add:
                        unaryOperator = PythonOperator.Pos;
                        break;
                    case TokenKind.Subtract:
                        unaryOperator = PythonOperator.Negate;
                        break;
                    case TokenKind.Twiddle:
                        unaryOperator = PythonOperator.Invert;
                        break;
                    default:
                        unaryOperator = PythonOperator.None;
                        break;
                }

                if (unaryOperator == PythonOperator.None) break;

                if (operators.Count >= Math.Min(
                        GlobalParent.PyContext.RecursionLimit,
                        1000)) {
                    throw PythonOps.RecursionError(
                        "maximum recursion depth exceeded while parsing an expression");
                }
                NextToken();
                operators.Add(unaryOperator);
                starts.Add(start);
            }

            if (operators.Count == 0
                && PeekToken(TokenKind.KeywordNot)) {
                int start = _lookahead.Span.Start;
                ReportSyntaxError(
                    "'not' after an operator must be parenthesized");
                int end = _lookahead.Span.End;
                NextToken();
                ErrorExpression error = new();
                error.SetLoc(_globalParent, start, end);
                return error;
            }

            if (operators.Count == 1
                && operators[0] == PythonOperator.Negate
                && PeekToken().Kind == TokenKind.Constant
                && PeekToken().Value is BigInteger value
                && value.AsUInt32(out uint intValue)
                && intValue == 0x80000000) {
                NextToken();
                var minimum = new ConstantExpression(int.MinValue);
                minimum.SetLoc(_globalParent, starts[0], GetEnd());
                return minimum;
            }

            Expression ret = ParsePower();
            for (int i = operators.Count - 1; i >= 0; i--) {
                ret = new UnaryExpression(operators[i], ret);
                ret.SetLoc(_globalParent, starts[i], ret.EndIndex);
            }
            return ret;
        }

        // power: atom_expr ['**' factor]
        private Expression ParsePower() {
            Expression ret = ParseAtomExpr();
            if (MaybeEat(TokenKind.Power)) {
                var start = ret.StartIndex;
                ret = new BinaryExpression(PythonOperator.Power, ret, ParseFactor());
                ret.SetLoc(_globalParent, start, GetEnd());
            }
            return ret;
        }

        // atom_expr: ['await'] atom trailer*
        private Expression ParseAtomExpr() {
            var isAsync = MaybeEat(TokenKind.KeywordAwait);
            if (isAsync) {
                FunctionDefinition current = CurrentFunction;
                if (_inTypeParameterExpression == 0
                    && _generatorExpressionDepth == 0
                    && !CanAwaitHere(current)) {
                    ReportSyntaxError("'await' outside async function");
                }
                if (_generatorExpressionDepth > 0) {
                    _generatorExpressionIsAsync = true;
                }
#if !FEATURE_NET_ASYNC
                // Under the generator-based async path, `await` desugars to `yield from`,
                // so the enclosing function must be marked a generator.
                // Under FEATURE_NET_ASYNC, the body is lowered through AsyncExpression and is *not* a Python generator
                // so this mark assignment is being skipped here.
                if (current is not null) {
                    current.IsGenerator = true;
                    current.GeneratorStop = GeneratorStop;
                }
#endif
            }

            Expression ret = ParseAtom();
            ret = AddTrailers(ret);
            if (isAsync) {
                var start = ret.StartIndex;
                ret = new AwaitExpression(ret);
                ret.SetLoc(_globalParent, start, GetEnd());
            }
            return ret;
        }

        //atom: ('(' [yield_expr|testlist_comp] ')' |
        //  '[' [testlist_comp] ']' |
        //  '{' [dictorsetmaker] '}' |
        //  NAME | NUMBER | STRING+ | '...' | 'None' | 'True' | 'False')
        //        ^^^^^^^^^^^^^^^^^^^^ CONSTANT ^^^^^^^^^^^^^^^^^^^^^^^
        private Expression ParseAtom() {
            Token t = PeekToken();
            Expression ret;
            switch (t.Kind) {
                case TokenKind.LeftParenthesis: // parenth_form, generator_expression, yield_atom
                    NextToken();
                    return FinishTupleOrGenExp();
                case TokenKind.LeftBracket:     // list_display
                    NextToken();
                    return FinishListValue();
                case TokenKind.LeftBrace:       // dict_display
                    NextToken();
                    return FinishDictOrSetValue();
                case TokenKind.Name:            // identifier
                    NextToken();
                    string name = (string)t.Value;
                    ParserSink?.StartName(GetSourceSpan(), name);
                    ret = new NameExpression(FixName(name));
                    ret.SetLoc(_globalParent, GetStart(), GetEnd());
                    return ret;
                case TokenKind.Constant:        // literal
                    NextToken();
                    var start = GetStart();
                    object cv = t.Value;
                    if (cv is string) {
                        ret = FinishJoinedString(t, start);
                    } else if (cv is Bytes bytes) {
                        ret = new ConstantExpression(FinishBytesPlus(bytes));
                    } else {
                        ret = new ConstantExpression(cv);
                    }

                    ret.SetLoc(_globalParent, start, GetEnd());
                    return ret;
                default:
                    if (IsStatementStartToken(PeekToken().Kind)
                        && (_parsingConditionalElse
                            || PeekLookahead(1).Token.Kind
                                == TokenKind.KeywordIf)) {
                        int errorStart = _lookahead.Span.Start;
                        int errorEnd = _lookahead.Span.End;
                        ReportSyntaxError(
                            errorStart,
                            errorEnd,
                            _parsingConditionalElse
                                ? "expected expression after 'else', but statement is given"
                                : "expected expression before 'if', but statement is given");
                        NextToken();
                        ErrorExpression error = new();
                        error.SetLoc(
                            _globalParent,
                            errorStart,
                            errorEnd);
                        return error;
                    }
                    ReportSyntaxError(_lookahead.Token, _lookahead.Span, ErrorCodes.SyntaxError, _allowIncomplete || _tokenizer.EndContinues);

                    // error node
                    ret = new ErrorExpression();
                    ret.SetLoc(_globalParent, _lookahead.Span.Start, _lookahead.Span.End);
                    return ret;
            }
        }

        private static bool IsStatementStartToken(TokenKind kind) {
            return kind is TokenKind.KeywordPass
                or TokenKind.KeywordBreak
                or TokenKind.KeywordContinue
                or TokenKind.KeywordReturn
                or TokenKind.KeywordRaise
                or TokenKind.KeywordDel
                or TokenKind.KeywordYield
                or TokenKind.KeywordAssert
                or TokenKind.KeywordImport
                or TokenKind.KeywordFrom;
        }

        private bool LooksLikeCaseClause() {
            int index = _lookahead.Span.End;
            while (index < _sourceCode.Length) {
                char ch = _sourceCode[index++];
                if (ch == ':') {
                    return true;
                }
                if (ch is '\r' or '\n' or ';') {
                    return false;
                }
            }
            return false;
        }

#nullable enable

        private string ParseFormattedString(
            FormattedStringToken t,
            string? s,
            List<Expression> expressions,
            int plainStart = -1,
            int plainEnd = -1) {
            if (!string.IsNullOrEmpty(s)) {
                var plain = new ConstantExpression(s);
                if (plainStart >= 0) {
                    AttachExpression(plain, plainStart, plainEnd);
                }
                expressions.Add(plain);
            }

            expressions.AddRange(
                this.DoParseFString(
                    t.Image.AsSpan(),
                    t.isRaw,
                    t.ContentStart,
                    t.IsTriple).Values);

            return string.Empty;
        }

        private Expression FinishJoinedString(Token t, int start) {
            if (t is FormattedStringToken { IsTemplate: true } templateToken) {
                RequireFeatureVersion(14, "template strings");
                TemplateStringExpression template =
                    this.DoParseTemplateString(
                        templateToken.Image.AsSpan(),
                        templateToken.isRaw,
                        baseOffset: 0);
                List<string> strings = new(template.Strings);
                List<TemplateInterpolation> interpolations =
                    new(template.Interpolations);
                List<int> stringStarts = new(template.StringStarts);
                bool merged = false;
                while (PeekToken() is FormattedStringToken {
                    IsTemplate: true
                } nextTemplateToken) {
                    merged = true;
                    NextToken();
                    TemplateStringExpression nextTemplate =
                        this.DoParseTemplateString(
                            nextTemplateToken.Image.AsSpan(),
                            nextTemplateToken.isRaw,
                            baseOffset: 0);
                    strings[^1] += nextTemplate.Strings[0];
                    strings.AddRange(nextTemplate.Strings.Skip(1));
                    interpolations.AddRange(nextTemplate.Interpolations);
                    stringStarts.AddRange(nextTemplate.StringStarts.Skip(1));
                }
                if (PeekToken() is FormattedStringToken or ConstantValueToken) {
                    ReportSyntaxError(
                        "cannot mix t-string literals with string or bytes literals");
                }
                if (merged) {
                    template = new TemplateStringExpression(
                        strings.ToArray(),
                        interpolations.ToArray(),
                        stringStarts.ToArray());
                }
                template.SetLoc(
                    _globalParent,
                    start,
                    GetEnd());
                return template;
            }

            string s;
            List<Expression> expressions;
            int plainStart = -1;
            int plainEnd = -1;

            // process the last token
            if (t is FormattedStringToken) {
                expressions = new List<Expression>();
                s = ParseFormattedString((FormattedStringToken)t, null, expressions);
            } else {
                Debug.Assert(t is ConstantValueToken);
                s = FinishStringPlus((string)t.Value);
                if (PeekToken() is not FormattedStringToken) {
                    return new ConstantExpression(s);
                }
                plainStart = start;
                plainEnd = GetEnd();
                expressions = new List<Expression>();
            }

            // process the rest of the tokens
            t = PeekToken();
            while (t is FormattedStringToken fst) {
                if (fst.IsTemplate) {
                    ReportSyntaxError(
                        "cannot mix t-string literals with string or bytes literals");
                    break;
                }
                s = ParseFormattedString(fst, s, expressions, plainStart, plainEnd);
                plainStart = -1;
                plainEnd = -1;
                NextToken();
                t = PeekToken();
            }

            while (t is ConstantValueToken) {
                bool stop = false;
                plainStart = _lookahead.Span.Start;
                while (t is ConstantValueToken) {
                    if (t.Value is string cvs) {
                        s += cvs;
                        NextToken();
                        t = PeekToken();
                    } else {
                        ReportSyntaxError(t.Value is Bytes ? "cannot mix bytes and nonbytes literals" : "invalid syntax");
                        stop = true;
                        break;
                    }
                }
                plainEnd = GetEnd();
                if (stop) break;

                while (t is FormattedStringToken fst) {
                    if (fst.IsTemplate) {
                        ReportSyntaxError(
                            "cannot mix t-string literals with string or bytes literals");
                        break;
                    }
                    s = ParseFormattedString(fst, s, expressions, plainStart, plainEnd);
                    plainStart = -1;
                    plainEnd = -1;
                    NextToken();
                    t = PeekToken();
                }
            }

            if (!string.IsNullOrEmpty(s)) {
                var plain = new ConstantExpression(s);
                if (plainStart >= 0) {
                    AttachExpression(plain, plainStart, plainEnd);
                }
                expressions.Add(plain);
            }

            return new JoinedStringExpression(
                MergeFStringConstants(expressions));
        }

        private List<Expression> MergeFStringConstants(
            List<Expression> expressions) {
            List<Expression> merged = new(expressions.Count);
            foreach (Expression expression in expressions) {
                if (expression is ConstantExpression {
                        Value: string current
                    } currentConstant
                    && merged.Count > 0
                    && merged[^1] is ConstantExpression {
                        Value: string previous
                    } previousConstant) {
                    ConstantExpression combined = new(previous + current);
                    combined.SetLoc(
                        _globalParent,
                        previousConstant.StartIndex,
                        currentConstant.EndIndex);
                    merged[^1] = combined;
                } else {
                    merged.Add(expression);
                }
            }
            return merged;
        }

        private string FinishStringPlus(string s) {
            Token t = PeekToken();
            while (t is ConstantValueToken) {
                if (t.Value is string cvs) {
                    s += cvs;
                    NextToken();
                    t = PeekToken();
                } else {
                    ReportSyntaxError(t.Value is Bytes ? "cannot mix bytes and nonbytes literals" : "invalid syntax");
                    break;
                }
            }
            return s;
        }

        private Bytes FinishBytesPlus(Bytes s) {
            Token t = PeekToken();
            while (t is ConstantValueToken) {
                if (t.Value is Bytes cvs) {
                    s += cvs;
                    NextToken();
                    t = PeekToken();
                } else {
                    ReportSyntaxError(t.Value is string ? "cannot mix bytes and nonbytes literals" : "invalid syntax");
                    break;
                }
            }
            if (t is FormattedStringToken { IsTemplate: true }) {
                ReportSyntaxError(
                    "cannot mix t-string literals with string or bytes literals");
            } else if (t is FormattedStringToken) {
                ReportSyntaxError("cannot mix bytes and nonbytes literals");
            }
            return s;
        }

#nullable restore

        private Expression AddTrailers(Expression ret) {
            return AddTrailers(ret, true);
        }

        // trailer: '(' [ arglist_genexpr ] ')' | '[' subscriptlist ']' | '.' NAME
        private Expression AddTrailers(Expression ret, bool allowGeneratorExpression) {
            bool prevAllow = _allowIncomplete;
            try {
                _allowIncomplete = true;
                while (true) {
                    switch (PeekToken().Kind) {
                        case TokenKind.LeftParenthesis:
                            if (!allowGeneratorExpression) return ret;

                            NextToken();
                            IReadOnlyList<Node> args = FinishArgListOrGenExpr();
                            CallExpression call = FinishCallExpr(ret, args);
                            call.SetLoc(_globalParent, ret.StartIndex, GetEnd());
                            ret = call;
                            break;
                        case TokenKind.LeftBracket:
                            NextToken();
                            Expression index = ParseSubscriptList();
                            IndexExpression ie = new IndexExpression(ret, index);
                            ie.SetLoc(_globalParent, ret.StartIndex, GetEnd());
                            ret = ie;
                            break;
                        case TokenKind.Dot:
                            NextToken();
                            string name = ReadName();
                            MemberExpression fe = new MemberExpression(ret, name);
                            fe.SetLoc(_globalParent, ret.StartIndex, GetEnd());
                            ret = fe;
                            break;
                        case TokenKind.Constant:
                            // abc.1, abc"", abc 1L, abc 0j
                            if (ret is ConstantExpression) {
                                return ret;
                            }
                            if (ret is NameExpression { Name: "print" or "exec" }) return ret; // let this pass, it'll be caught later
                            ReportSyntaxError("invalid syntax");
                            return Error();
                        default:
                            return ret;
                    }
                }
            } finally {
                _allowIncomplete = prevAllow;
            }
        }

        //subscriptlist: subscript (',' subscript)* [',']
        //subscript: expression | [expression] ':' [expression] [sliceop]
        //sliceop: ':' [expression]
        private Expression ParseSubscriptList() {
            const TokenKind terminator = TokenKind.RightBracket;
            var start0 = GetStart();
            bool trailingComma = false;
            bool hasStarredSubscript = false;

            List<Expression> l = new List<Expression>();
            while (true) {
                Expression e;
                if (MaybeEat(TokenKind.Multiply)) {
                    // Pyright: _parseSubscriptList permits unpack nodes.
                    hasStarredSubscript = true;
                    int starredStart = GetStart();
                    bool invalidStar = false;
                    if (NeverTestToken(PeekToken())
                        || PeekToken(TokenKind.Colon)) {
                        ReportSyntaxError(
                            "Invalid star expression");
                        e = new ErrorExpression();
                        invalidStar = true;
                    } else if (PeekToken(TokenKind.LeftParenthesis)
                        && StarredParenthesisContainsSlice()) {
                        ReportSyntaxError(
                            "Invalid star expression");
                        SkipBalancedParenthesis();
                        e = new ErrorExpression();
                        invalidStar = true;
                    } else {
                        e = new StarredExpression(ParseTest());
                    }
                    e.SetLoc(_globalParent, starredStart, GetEnd());
                    if (!invalidStar
                        && PeekToken(TokenKind.Colon)) {
                        ReportSyntaxError(
                            "invalid syntax");
                    }
                } else if (MaybeEat(TokenKind.Colon)) {
                    e = FinishSlice(null, GetStart());
                } else {
                    if (PeekToken(TokenKind.LeftParenthesis)
                        && ParenthesisContainsStarSlice()) {
                        ReportSyntaxError("invalid syntax");
                        SkipBalancedParenthesis();
                        e = new ErrorExpression();
                    } else {
                        e = ParseNamedExprTest();
                    }
                    if (MaybeEat(TokenKind.Colon)) {
                        e = FinishSlice(e, e.StartIndex);
                    }
                }

                l.Add(e);
                if (!MaybeEat(TokenKind.Comma)) {
                    Eat(terminator);
                    trailingComma = false;
                    break;
                }

                trailingComma = true;
                if (MaybeEat(terminator)) {
                    break;
                }
            }
            Expression ret = MakeTupleOrExpr(l, trailingComma, true);
            if (hasStarredSubscript
                && ret is not TupleExpression) {
                ret = new TupleExpression(true, l.ToArray());
            }
            int expressionStart = l.Count > 0
                ? l[0].StartIndex
                : start0;
            int expressionEnd = l.Count > 0
                ? l[^1].EndIndex
                : GetEnd();
            ret.SetLoc(
                _globalParent,
                expressionStart,
                expressionEnd);
            return ret;
        }

        private bool StarredParenthesisContainsSlice() {
            int depth = 0;
            for (int i = _lookahead.Span.Start;
                i < _sourceCode.Length;
                i++) {
                char ch = _sourceCode[i];
                if (ch == '(') {
                    depth++;
                } else if (ch == ')') {
                    depth--;
                    if (depth == 0) {
                        return false;
                    }
                } else if (ch == ':' && depth == 1) {
                    return true;
                }
            }
            return false;
        }

        private void SkipBalancedParenthesis() {
            int depth = 0;
            do {
                TokenKind kind = PeekToken().Kind;
                if (kind == TokenKind.LeftParenthesis) {
                    depth++;
                } else if (kind == TokenKind.RightParenthesis) {
                    depth--;
                }
                NextToken();
            } while (depth > 0
                && !PeekToken(TokenKind.EndOfFile));
        }

        private Expression ParseSliceEnd() {
            Expression e2 = null;
            switch (PeekToken().Kind) {
                case TokenKind.Comma:
                case TokenKind.RightBracket:
                    break;
                default:
                    if (PeekToken(TokenKind.LeftParenthesis)
                        && ParenthesisContainsStarSlice()) {
                        ReportSyntaxError("invalid syntax");
                        SkipBalancedParenthesis();
                        e2 = new ErrorExpression();
                    } else {
                        e2 = ParseTest();
                    }
                    break;
            }
            return e2;
        }

        private bool ParenthesisContainsStarSlice() {
            bool sawStar = false;
            int depth = 0;
            for (int i = _lookahead.Span.Start;
                i < _sourceCode.Length;
                i++) {
                char ch = _sourceCode[i];
                if (ch == '(') {
                    depth++;
                } else if (ch == ')') {
                    depth--;
                    if (depth == 0) {
                        return false;
                    }
                } else if (depth == 1 && ch == '*') {
                    sawStar = true;
                } else if (depth == 1
                    && ch == ':'
                    && sawStar) {
                    return true;
                }
            }
            return false;
        }

        private Expression FinishSlice(Expression e0, int start) {
            Expression e1 = null;
            Expression e2 = null;

            switch (PeekToken().Kind) {
                case TokenKind.Comma:
                case TokenKind.RightBracket:
                    break;
                case TokenKind.Colon:
                    // x[?::?]
                    NextToken();
                    e2 = ParseSliceEnd();
                    break;
                default:
                    // x[?:val:?]
                    if (PeekToken(TokenKind.LeftParenthesis)
                        && ParenthesisContainsStarSlice()) {
                        ReportSyntaxError("invalid syntax");
                        SkipBalancedParenthesis();
                        e1 = new ErrorExpression();
                    } else {
                        e1 = ParseTest();
                    }
                    if (MaybeEat(TokenKind.Colon)) {
                        e2 = ParseSliceEnd();
                    }
                    break;
            }
            var ret = new SliceExpression(e0, e1, e2);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        // exprlist: (expr|star_expr) (',' (expr|star_expr))* [',']
        private List<Expression> ParseExprList(out bool trailingComma) {
            var expressions = new List<Expression>();
            while (true) {
                expressions.Add(PeekToken(TokenKind.Multiply) ? ParseStarExpr() : ParseExpr());

                if (!MaybeEat(TokenKind.Comma)) {
                    trailingComma = false;
                    break;
                }

                if (NeverTestToken(PeekToken()) && !PeekToken(TokenKind.Multiply)) {
                    trailingComma = true;
                    break;
                }
            }

            return expressions;
        }

        // arglist:
        //             expression                     rest_of_arguments
        //             expression "=" expression      rest_of_arguments
        //             expression "for" gen_expr_rest
        //
        private IReadOnlyList<Node> FinishArgListOrGenExpr() {
            Node a = null;

            ParserSink?.StartParameters(GetSourceSpan());

            Token t = PeekToken();
            if (t.Kind != TokenKind.RightParenthesis && t.Kind != TokenKind.Multiply && t.Kind != TokenKind.Power) {
                var start = GetStart();
                Expression e = ParseNamedExprTest();
                if (e is ErrorExpression) {
                    return null;
                }

                // Generator expression
                if (IsCompForStart()) {
                    a = ParseGeneratorExpression(e);
                    if (!PeekToken(TokenKind.RightParenthesis)) {
                        ReportSyntaxError(
                            e.StartIndex,
                            GetEnd(),
                            "Generator expression must be parenthesized");
                    }
                    Eat(TokenKind.RightParenthesis);
                    a.SetLoc(_globalParent, start, GetEnd());
                    ParserSink?.EndParameters(GetSourceSpan());
                    return new Node[1] { a }; // Generator expression is the argument
                }

                if (e is NamedExpression) {
                    a = e;
                } else if (MaybeEat(TokenKind.Assign)) { // Keyword argument
                    a = FinishKeywordArgument(e);
                } else {
                    a = e;
                }

                //  Was this all?
                //
                if (MaybeEat(TokenKind.Comma)) {
                    ParserSink?.NextParameter(GetSourceSpan());
                } else {
                    if (!PeekToken(TokenKind.RightParenthesis)
                        && IsStringExpression(e)) {
                        ReportSyntaxError(
                            e.EndIndex - 1,
                            e.EndIndex,
                            "Perhaps you forgot a comma");
                    }
                    Eat(TokenKind.RightParenthesis);
                    ParserSink?.EndParameters(GetSourceSpan());
                    return new Node[1] { a };
                }
            }

            return FinishArgumentList(a);
        }

        private Keyword FinishKeywordArgument(Expression t) {
            if (t is NameExpression n) {
                CheckReservedBinding(n.Name);
                if (NeverTestToken(PeekToken())) {
                    ReportSyntaxError("expected argument value expression");
                }
                Expression val = ParseTest();
                RejectUnparenthesizedNamedExpression();
                var arg = new Keyword(n.Name, val);
                arg.SetLoc(_globalParent, n.StartIndex, val.EndIndex);
                return arg;
            } else {
                string assignmentError = t switch {
                    NameExpression { Name: "__debug__" }
                        => "cannot assign to __debug__",
                    ConstantExpression { Value: bool value }
                        => value
                            ? "cannot assign to True"
                            : "cannot assign to False",
                    ConstantExpression { Value: null }
                        => "cannot assign to None",
                    _ => "expression cannot contain assignment, perhaps you meant \"==\"?",
                };
                ReportSyntaxError(
                    t.StartIndex,
                    t.EndIndex,
                    assignmentError);
                var arg = new Keyword(null, t);
                arg.SetLoc(_globalParent, t.StartIndex, t.EndIndex);
                return arg;
            }
        }

        private void CheckUniqueArgument(List<Node> names, Keyword arg) {
            if (arg.Name != null) {
                for (int i = 0; i < names.Count; i++) {
                    if (names[i] is Keyword k && k.Name == arg.Name) {
                        if ((!_sourceCodeContainsDollar
                                || _sourceCode.IndexOf(
                                '$',
                                arg.EndIndex) < 0)) {
                            ReportSyntaxError(
                                arg.StartIndex,
                                arg.EndIndex,
                                $"keyword argument repeated: {arg.Name}");
                        }
                    }
                }
            }
        }

        //arglist: (argument ',')* (argument [',']| '*' expression [',' '**' expression] | '**' expression)
        //argument: [expression '='] expression    # Really [keyword '='] expression
        private IReadOnlyList<Node> FinishArgumentList(
            Node first,
            bool allowGeneratorExpression = true) {
            const TokenKind terminator = TokenKind.RightParenthesis;
            List<Node> l = new List<Node>();

            if (first != null) {
                l.Add(first);
            }

            // Parse remaining arguments
            while (true) {
                if (MaybeEat(terminator)) {
                    break;
                }
                Node a;
                if (MaybeEat(TokenKind.Multiply)) {
                    var start = GetStart();
                    // no _hasStarExpressions: *args in a call or class bases is always valid, so StarredExpressionChecker has nothing to report
                    Expression starred;
                    if (NeverTestToken(PeekToken())
                        || PeekToken(TokenKind.Colon)) {
                        ReportSyntaxError(
                            "Invalid star expression");
                        starred = new ErrorExpression();
                    } else {
                        starred = ParseTest();
                        if (IsCompForStart()) {
                            var generatorItem = new StarredExpression(starred);
                            generatorItem.SetLoc(_globalParent, start, GetEnd());
                            Expression generator =
                                ParseGeneratorExpression(generatorItem);
                            generator.SetLoc(_globalParent, start, GetEnd());
                            l.Add(generator);
                            Eat(terminator);
                            ParserSink?.EndParameters(GetSourceSpan());
                            return l;
                        }
                    }
                    if (MaybeEat(TokenKind.Assign)) {
                        ReportSyntaxError(
                            starred.StartIndex,
                            starred.EndIndex,
                            "cannot assign to iterable argument unpacking");
                        ParseTest();
                    }
                    a = new StarredExpression(starred);
                    a.SetLoc(_globalParent, start, GetEnd());
                } else if (MaybeEat(TokenKind.Power)) {
                    var e = ParseTest();
                    if (MaybeEat(TokenKind.Assign)) {
                        ReportSyntaxError(
                            e.StartIndex,
                            e.EndIndex,
                            "cannot assign to keyword argument unpacking");
                        ParseTest();
                    }
                    a = new Keyword(null, e);
                    a.SetLoc(_globalParent, e.StartIndex, e.EndIndex);
                } else {
                    var e = ParseNamedExprTest();
                    if (IsCompForStart()) {
                        int generatorStart = e.StartIndex;
                        e = ParseGeneratorExpression(e);
                        ReportSyntaxError(
                            generatorStart,
                            GetEnd(),
                            allowGeneratorExpression
                                ? "Generator expression must be parenthesized"
                                : "invalid syntax");
                    }
                    if (e is NamedExpression) {
                        a = e;
                    } else if (MaybeEat(TokenKind.Assign)) {
                        a = FinishKeywordArgument(e);
                        CheckUniqueArgument(l, (Keyword)a);
                    } else {
                        a = e;
                    }
                }
                l.Add(a);
                if (MaybeEat(TokenKind.Comma)) {
                    ParserSink?.NextParameter(GetSourceSpan());
                } else {
                    Eat(terminator);
                    break;
                }
            }

            ParserSink?.EndParameters(GetSourceSpan());

            return l;
        }

        private static bool IsStringExpression(Expression expression) {
            return expression is ConstantExpression {
                Value: string
            } || expression is JoinedStringExpression;
        }

        private Expression ParseStarredTestList() {
            if (!PeekToken(TokenKind.Multiply)) {
                return ParseTestList();
            }

            // Pyright: _parseTestOrStarListAsExpression.
            var expressions = new List<Expression>();
            bool trailingComma = false;
            while (true) {
                expressions.Add(PeekToken(TokenKind.Multiply)
                    ? ParseStarExpr()
                    : ParseTest());
                if (!MaybeEat(TokenKind.Comma)) {
                    break;
                }
                trailingComma = true;
                if (NeverTestToken(PeekToken())) {
                    break;
                }
                trailingComma = false;
            }
            return MakeTupleOrExpr(expressions, trailingComma);
        }

        // testlist: test (',' test)* [',']
        private List<Expression> ParseTestList(out bool trailingComma) {
            List<Expression> l = new List<Expression>();
            trailingComma = false;
            while (true) {
                if (NeverTestToken(PeekToken())) break;
                l.Add(ParseTest());
                if (!MaybeEat(TokenKind.Comma)) {
                    trailingComma = false;
                    break;
                }
                trailingComma = true;
            }
            return l;
        }

        // testlist: test (',' test)* [',']
        private Expression ParseTestList() {
            if (!NeverTestToken(PeekToken())) {
                var expr = ParseTest();
                if (!MaybeEat(TokenKind.Comma)) {
                    return expr;
                }

                return ParseTestList(expr);
            } else {
                return ParseTestListError();
            }

            Expression ParseTestList(Expression expr) {
                List<Expression> l = new List<Expression>();
                l.Add(expr);

                bool trailingComma = true;
                while (true) {
                    if (NeverTestToken(PeekToken())) break;
                    l.Add(ParseTest());
                    if (!MaybeEat(TokenKind.Comma)) {
                        trailingComma = false;
                        break;
                    }
                }
                return MakeTupleOrExpr(l, trailingComma);
            }
        }

        // star_expr: ' * ' expr
        private Expression ParseStarExpr() {
            Eat(TokenKind.Multiply);
            var start = GetStart();
            var expr = new StarredExpression(ParseExpr());
            expr.SetLoc(_globalParent, start, GetEnd());
            _hasStarExpressions = true;
            return expr;
        }

        // testlist_star_expr: (test|star_expr) (',' (test|star_expr))* [',']
        private Expression ParseTestListStarExpr() {
            Expression expr;

            // (test|star_expr)
            if (PeekToken(TokenKind.Multiply)) {
                expr = ParseStarExpr();
            } else if (!NeverTestToken(PeekToken())) {
                expr = ParseTest();
            } else {
                // instructed to parse a testlist_star_expr, but it contains no elements, when it must contain at
                // least 1.
                return ParseTestListError();
            }

            if (!MaybeEat(TokenKind.Comma)) {
                // there is no comma so that is the end of the list.
                return expr;
            }

            // the presence of a comma indicates that the list may contain more elements
            var expressions = new List<Expression> { expr };

            var trailingComma = true;
            while (true) {
                if (PeekToken(TokenKind.Multiply)) {
                    expressions.Add(ParseStarExpr());
                } else if (!NeverTestToken(PeekToken())) {
                    expressions.Add(ParseTest());
                } else {
                    // no element
                    break;
                }

                if (!MaybeEat(TokenKind.Comma)) {
                    trailingComma = false;
                    break;
                }
            }

            return MakeTupleOrExpr(expressions, trailingComma);
        }

        private Expression ParseTestListError() {
            if (MaybeEat(TokenKind.Indent)) {
                // the error is on the next token which has a useful location, unlike the indent - note we don't have an
                // indent if we're at an EOF.  It'a also an indentation error instead of a syntax error.
                NextToken();
                ReportSyntaxError(GetStart(), GetEnd(), "unexpected indent", ErrorCodes.IndentationError);
            } else {
                ReportSyntaxError(_lookahead);
            }

            return new ErrorExpression();
        }

        private Expression FinishExpressionListAsExpr(Expression expr) {
            var start = GetStart();
            bool trailingComma = true;
            var expressions = new List<Expression> { expr };

            while (true) {
                if (PeekToken(TokenKind.Multiply)) {
                    expr = ParseStarExpr();
                } else if (!NeverTestToken(PeekToken())) {
                    expr = ParseNamedExprTest();
                } else {
                    break;
                }

                expressions.Add(expr);
                if (!MaybeEat(TokenKind.Comma)) {
                    trailingComma = false;
                    break;
                }
            }

            Expression ret = MakeTupleOrExpr(expressions, trailingComma);
            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        //
        //  testlist_gexp: expression ( genexpr_for | (',' expression)* [','] )
        //
        private Expression FinishTupleOrGenExp() {
            var lStart = GetStart();
            var lEnd = GetEnd();
            int grouping = _tokenizer.GroupingLevel;
            bool hasRightParenthesis;

            Expression ret;
            //  Empty tuple
            if (MaybeEat(TokenKind.RightParenthesis)) {
                ret = MakeTupleOrExpr(new List<Expression>(), false);
                hasRightParenthesis = true;
            } else if (MaybeEat(TokenKind.KeywordYield)) {
                ret = ParseYieldExpression();
                Eat(TokenKind.RightParenthesis);
                hasRightParenthesis = true;
            } else {
                bool prevAllow = _allowIncomplete;
                try {
                    _allowIncomplete = true;

                    var expr = PeekToken(TokenKind.Multiply) ? ParseStarExpr() : ParseNamedExprTest();
                    if (MaybeEat(TokenKind.Comma)) {
                        // "(" expression "," ...
                        ret = FinishExpressionListAsExpr(expr);
                    } else if (IsCompForStart()) {
                        // "(" expression "for" ...
                        ret = ParseGeneratorExpression(expr);
                    } else {
                        // "(" expression ")"
                        ret = expr is ParenthesisExpression ? expr : new ParenthesisExpression(expr);
                    }
                    if (PeekToken(TokenKind.Assign)
                        && ret.CheckAssign() is { } assignError) {
                        ReportSyntaxError(
                            ret.StartIndex,
                            ret.EndIndex,
                            FormatAssignmentError(
                                ret,
                                assignError),
                            ErrorCodes.SyntaxError
                                | ErrorCodes.NoCaret);
                    }
                    hasRightParenthesis = Eat(TokenKind.RightParenthesis);
                } finally {
                    _allowIncomplete = prevAllow;
                }
            }

            var rStart = GetStart();
            var rEnd = GetEnd();

            if (hasRightParenthesis) {
                ParserSink?.MatchPair(new SourceSpan(_tokenizer.IndexToLocation(lStart), _tokenizer.IndexToLocation(lEnd)),
                    new SourceSpan(_tokenizer.IndexToLocation(rStart), _tokenizer.IndexToLocation(rEnd)), grouping);
            }

            ret.SetLoc(_globalParent, lStart, rEnd);
            return ret;
        }

        //  genexpr_for  ::= "for" target_list "in" or_test [genexpr_iter]
        //  genexpr_iter ::= (genexpr_for | genexpr_if) *
        //
        //  "for" has NOT been eaten before entering this method
        private Expression ParseGeneratorExpression(Expression expr) {
            int previousDepth = _generatorExpressionDepth++;
            bool previousAsync = _generatorExpressionIsAsync;
            // The element expression has already been parsed and may have set
            // this flag for an await; preserve it for the implicit function.
            _generatorExpressionIsAsync =
                previousAsync
                || TopLevelAwaitDetector.Contains(expr);
            Statement root = ParseGenExprFor();
            Statement current = root;

            for (; ; ) {
                if (IsCompForStart()) {
                    current = NestGenExpr(current, ParseGenExprFor());
                } else if (PeekToken(Tokens.KeywordIfToken)) {
                    current = NestGenExpr(current, ParseGenExprIf());
                } else {
                    TryReportMisspelledKeyword();
                    // Generator Expressions have an implicit function definition and yield around their expression.
                    //  (x for i in R)
                    // becomes:
                    //   def f():
                    //     for i in R: yield (x)
                    Expression yieldValue = expr is StarredExpression starred
                        ? new YieldFromExpression(starred.Value)
                        : new YieldExpression(expr);
                    ExpressionStatement ys = new ExpressionStatement(yieldValue);
                    ys.Expression.SetLoc(_globalParent, expr.IndexSpan);
                    ys.SetLoc(_globalParent, expr.IndexSpan);
                    NestGenExpr(current, ys);
                    break;
                }
            }

            // We pass the outermost iterable in as a parameter because Python semantics
            // say that this one piece is computed at definition time rather than iteration time
            const string fname = "<genexpr>";
            Parameter parameter = new Parameter("__gen_$_parm__", 0);
            FunctionDefinition func = new FunctionDefinition(
                fname,
                new Parameter[] { parameter },
                root,
                isAsync: _generatorExpressionIsAsync);
            func.QualName = GetQualifiedName(fname);
            func.IsGenerator = true;
            func.IsGeneratorExpression = true;
            func.GeneratorStop = GeneratorStop;
            func.SetLoc(_globalParent, root.StartIndex, GetEnd());
            func.HeaderIndex = root.EndIndex;

            //  Transform the root "for" statement
            Expression outermost = root switch {
                ForStatement statement => statement.List,
                AsyncForStatement statement => statement.List,
                _ => throw new InvalidOperationException(
                    "Unexpected generator expression iterator."),
            };
            NameExpression ne = new NameExpression("__gen_$_parm__");
            ne.SetLoc(_globalParent, outermost.IndexSpan);
            switch (root) {
                case ForStatement statement:
                    statement.List = ne;
                    break;
                case AsyncForStatement statement:
                    statement.List = ne;
                    break;
            }

            GeneratorExpression ret = new GeneratorExpression(func, outermost);
            ret.SetLoc(_globalParent, expr.StartIndex, GetEnd());
            _generatorExpressionDepth = previousDepth;
            _generatorExpressionIsAsync = previousAsync;
            return ret;
        }

        private static Statement NestGenExpr(Statement current, Statement nested) {
            if (current is ForStatement fes) {
                fes.Body = nested;
            } else if (current is AsyncForStatement asyncFor) {
                asyncFor.Body = nested;
            } else if (current is IfStatement ifs) {
                ifs.Tests[0].Body = nested;
            }
            return nested;
        }

        // "for" exprlist "in" or_test
        private Statement ParseGenExprFor() {
            var start = GetStart();
            bool isAsync = PeekToken(TokenKind.KeywordAsync);
            int asyncStart = start;
            if (isAsync) {
                _generatorExpressionIsAsync = true;
                Eat(TokenKind.KeywordAsync);
            }
            Eat(TokenKind.KeywordFor);
            bool trailingComma;
            List<Expression> l = ParseExprList(out trailingComma);
            Expression lhs = MakeTupleOrExpr(l, trailingComma);
            if (!PeekToken(TokenKind.KeywordIn)) {
                TryReportMisspelledKeyword();
                ReportSyntaxError(
                    "'in' expected after for-loop variables");
            } else {
                NextToken();
            }
            ValidateAssignmentTarget(lhs);

            Expression expr = null;
            expr = ParseOrTest();

            var end = GetEnd();
            if (isAsync) {
                var asyncFor = new AsyncForStatement(
                    lhs,
                    expr,
                    null,
                    null) {
                    HeaderIndex = end
                };
                asyncFor.SetLoc(
                    _globalParent,
                    asyncStart,
                    end);
                return asyncFor;
            }

            var statement = new ForStatement(
                lhs,
                expr,
                null,
                null) {
                HeaderIndex = end
            };
            statement.SetLoc(_globalParent, start, end);
            return statement;
        }

        //  genexpr_if: "if" test_nocond
        private IfStatement ParseGenExprIf() {
            var start = GetStart();
            Eat(TokenKind.KeywordIf);
            Expression expr = ParseTestNoCond();
            IfStatementTest ist = new IfStatementTest(expr, null);
            var end = GetEnd();
            ist.HeaderIndex = end;
            ist.SetLoc(_globalParent, start, end);
            IfStatement gei = new IfStatement(new IfStatementTest[] { ist }, null);
            gei.SetLoc(_globalParent, start, end);
            return gei;
        }

        // dict_display: '{' [dictorsetmaker] '}'
        // dictorsetmaker: ( ((test ':' test | '**' expr)
        //                    (comp_for | (',' (test ':' test | '**' expr))* [','])) |
        //                   ((test | star_expr)
        //                    (comp_for | (',' (test | star_expr))* [','])) )
        private Expression FinishDictOrSetValue() {
            var oStart = GetStart();
            var oEnd = GetEnd();

            List<SliceExpression> dictMembers = null;
            List<Expression> setMembers = null;
            bool prevAllow = _allowIncomplete;
            try {
                _allowIncomplete = true;
                while (true) {
                    if (MaybeEat(TokenKind.RightBrace)) { // empty dict literal
                        break;
                    }
                    bool first = false;
                    if (PeekToken(TokenKind.Power)) {
                        if (setMembers is not null) ReportSyntaxError("invalid syntax");
                        else if (dictMembers is null) {
                            dictMembers = new();
                            first = true;
                        }
                        NextToken();
                        var expr = ParseExpr();

                        var se = new SliceExpression(null, expr, null);
                        se.SetLoc(_globalParent, expr.StartIndex, expr.EndIndex);
                        dictMembers?.Add(se);
                        if (IsCompForStart()) {
                            if (!first) ReportSyntaxError("invalid syntax");
                            return FinishDictComp(expr, null, oStart, oEnd);
                        }
                    } else if (PeekToken(TokenKind.Multiply)) {
                        if (dictMembers is not null) ReportSyntaxError("invalid syntax");
                        else if (setMembers is null) {
                            setMembers = new();
                            first = true;
                        }
                        var expr = ParseStarExpr();

                        setMembers?.Add(expr);
                        if (IsCompForStart()) {
                            if (!first) ReportSyntaxError("invalid syntax");
                            return FinishSetComp(expr, oStart, oEnd);
                        }
                    } else {
                        Expression e1 = ParseNamedExprTest();
                        if (MaybeEat(TokenKind.Colon)) { // dict literal
                            if (e1 is NamedExpression) {
                                ReportSyntaxError(GetStart(), GetEnd(), "invalid syntax");
                            }
                            if (setMembers != null) {
                                ReportSyntaxError("invalid syntax");
                            } else if (dictMembers == null) {
                                dictMembers = new List<SliceExpression>();
                                first = true;
                            }
                            Expression e2;
                            if (PeekToken(TokenKind.Multiply)) {
                                ReportSyntaxError(
                                    "cannot use a starred expression in a dictionary value");
                                NextToken();
                                e2 = ParseTest();
                            } else if (PeekToken(TokenKind.KeywordFor)) {
                                ReportSyntaxError("invalid syntax");
                                e2 = new ErrorExpression();
                                e2.SetLoc(
                                    _globalParent,
                                    GetStart(),
                                    GetEnd());
                            } else if (NeverTestToken(PeekToken())) {
                                ReportSyntaxError(
                                    "expression expected after dictionary key and ':'");
                                e2 = new ErrorExpression();
                                e2.SetLoc(_globalParent, GetStart(), GetEnd());
                            } else {
                                e2 = ParseTest();
                            }

                            if (IsCompForStart()) {
                                if (!first) {
                                    ReportSyntaxError("invalid syntax");
                                }
                                return FinishDictComp(e1, e2, oStart, oEnd);
                            }

                            SliceExpression se = new SliceExpression(e1, e2, null);
                            se.SetLoc(_globalParent, e1.StartIndex, e2.EndIndex);
                            dictMembers?.Add(se);
                        } else { // set literal
                            if (dictMembers is not null) {
                                ReportSyntaxError(
                                    "':' expected after dictionary key");
                            }
                            if (dictMembers != null) {
                                ReportSyntaxError("invalid syntax");
                            } else if (setMembers == null) {
                                setMembers = new List<Expression>();
                                first = true;
                            }

                            if (IsCompForStart()) {
                                if (!first) {
                                    ReportSyntaxError(
                                        "did you forget parentheses around the comprehension target?");
                                    break;
                                }
                                return FinishSetComp(e1, oStart, oEnd);
                            }

                            // error recovery
                            setMembers?.Add(e1);
                        }
                    }

                    if (setMembers is { Count: > 1 }
                        && IsCompForStart()) {
                        ReportSyntaxError(
                            "did you forget parentheses around the comprehension target?");
                        break;
                    }

                    if (!MaybeEat(TokenKind.Comma)) {
                        if (!PeekToken(TokenKind.RightBrace)
                            && !PeekToken(TokenKind.EndOfFile)
                            && !IsCompForStart()
                            && !PeekToken(TokenKind.Assign)
                            && HasClosingGrouping('}')) {
                        if (!TryReportMisspelledKeyword()) {
                            ReportSyntaxError(
                                "invalid syntax. Perhaps you forgot a comma?");
                        }
                        }
                        Eat(TokenKind.RightBrace);
                        break;
                    }
                }
            } finally {
                _allowIncomplete = prevAllow;
            }

            var cStart = GetStart();
            var cEnd = GetEnd();

            ParserSink?.MatchPair(
                new SourceSpan(_tokenizer.IndexToLocation(oStart), _tokenizer.IndexToLocation(oEnd)),
                new SourceSpan(_tokenizer.IndexToLocation(cStart), _tokenizer.IndexToLocation(cEnd)),
                1);

            if (dictMembers != null || setMembers == null) {
                SliceExpression[] exprs;
                if (dictMembers != null) {
                    exprs = dictMembers.ToArray();
                } else {
                    exprs = Array.Empty<SliceExpression>();
                }
                DictionaryExpression ret = new DictionaryExpression(exprs);
                ret.SetLoc(_globalParent, oStart, cEnd);
                return ret;
            } else {
                SetExpression ret = new SetExpression(setMembers.ToArray());
                ret.SetLoc(_globalParent, oStart, cEnd);
                return ret;
            }
        }

        // comp_iter '}'
        private SetComprehension FinishSetComp(Expression item, int oStart, int oEnd) {
            ComprehensionIterator[] iters = ParseCompIter();
            Eat(TokenKind.RightBrace);

            var cStart = GetStart();
            var cEnd = GetEnd();
            ParserSink?.MatchPair(
                new SourceSpan(_tokenizer.IndexToLocation(oStart), _tokenizer.IndexToLocation(oEnd)),
                new SourceSpan(_tokenizer.IndexToLocation(cStart), _tokenizer.IndexToLocation(cEnd)),
                1);

            var ret = new SetComprehension(item, iters);
            ret.SetLoc(_globalParent, oStart, cEnd);
            return ret;
        }

        // comp_iter '}'
        private DictionaryComprehension FinishDictComp(Expression key, Expression value, int oStart, int oEnd) {
            ComprehensionIterator[] iters = ParseCompIter();
            Eat(TokenKind.RightBrace);

            var cStart = GetStart();
            var cEnd = GetEnd();

            ParserSink?.MatchPair(
                new SourceSpan(_tokenizer.IndexToLocation(oStart), _tokenizer.IndexToLocation(oEnd)),
                new SourceSpan(_tokenizer.IndexToLocation(cStart), _tokenizer.IndexToLocation(cEnd)),
                1);
            var ret = new DictionaryComprehension(key, value, iters);
            ret.SetLoc(_globalParent, oStart, cEnd);
            return ret;
        }

        // comp_iter: comp_for | comp_if
        private ComprehensionIterator[] ParseCompIter() {
            List<ComprehensionIterator> iters = new List<ComprehensionIterator>();
            ComprehensionFor firstFor = ParseCompFor();
            iters.Add(firstFor);

            while (true) {
                if (IsCompForStart()) {
                    iters.Add(ParseCompFor());
                } else if (PeekToken(Tokens.KeywordIfToken)) {
                    iters.Add(ParseCompIf());
                } else {
                    TryReportMisspelledKeyword();
                    break;
                }
            }

            return iters.ToArray();
        }

        // comp_for: 'for' exprlist 'in' or_test [comp_iter]
        private ComprehensionFor ParseCompFor() {
            int start = GetStart();
            bool isAsync = PeekToken(TokenKind.KeywordAsync);
            if (isAsync) {
                FunctionDefinition current = CurrentFunction;
                if (!CanAwaitHere(current)) {
                    ReportSyntaxError(
                        "'async for' outside async function");
                }
                Eat(TokenKind.KeywordAsync);
            }
            Eat(TokenKind.KeywordFor);
            bool trailingComma;
            List<Expression> l = ParseExprList(out trailingComma);

            // expr list is something like:
            //  ()
            //  a
            //  a,b
            //  a,b,c
            // we either want just () or a or we want (a,b) and (a,b,c)
            // so we can do tupleExpr.EmitSet() or loneExpr.EmitSet()

            Expression lhs = MakeTupleOrExpr(l, trailingComma);
            if (!PeekToken(TokenKind.KeywordIn)) {
                TryReportMisspelledKeyword();
                ReportSyntaxError(
                    "'in' expected after for-loop variables");
            } else {
                NextToken();
            }
            ValidateAssignmentTarget(lhs);

            Expression list = ParseOrTest();

            ComprehensionFor ret = new ComprehensionFor(
                lhs,
                list,
                isAsync);

            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private bool IsCompForStart()
            => PeekToken(Tokens.KeywordForToken)
                || PeekToken(TokenKind.KeywordAsync)
                    && PeekLookahead(1).Token.Kind
                        == TokenKind.KeywordFor;

        // testlist_comp: (test|star_expr) ( comp_for | (',' (test|star_expr))* [','] )
        private Expression FinishListValue() {
            var oStart = GetStart();
            var oEnd = GetEnd();
            var grouping = _tokenizer.GroupingLevel;

            Expression ret;
            if (MaybeEat(TokenKind.RightBracket)) {
                ret = new ListExpression();
            } else {
                var prevAllow = _allowIncomplete;
                try {
                    _allowIncomplete = true;

                    // (test|star_expr)
                    var expr = PeekToken(TokenKind.Multiply) ? ParseStarExpr() : ParseNamedExprTest();

                    // (comp_for | (',' (test|star_expr))* [','] )

                    // comp_for
                    if (IsCompForStart()) {
                        // although it's calling ParseCompIter(), because the peek token is a FOR it is going to
                        // do the right thing.
                        ret = new ListComprehension(expr, ParseCompIter());
                    } else {
                        // (',' (test|star_expr))* [',']
                        var items = new List<Expression> { expr };
                        while (MaybeEat(TokenKind.Comma)) {
                            if (PeekToken(TokenKind.Multiply)) {
                                items.Add(ParseStarExpr());
                            } else if (!NeverTestToken(PeekToken())) {
                                items.Add(ParseNamedExprTest());
                            } else {
                                // prevents the case of ','*
                                break;
                            }
                            if (IsCompForStart()) {
                                ReportSyntaxError(
                                    "did you forget parentheses around the comprehension target?");
                                break;
                            }
                        }

                        ret = new ListExpression(items.ToArray());
                    }

                    if (!PeekToken(TokenKind.RightBracket)
                        && !PeekToken(TokenKind.EndOfFile)
                        && !PeekToken(TokenKind.Assign)
                        && HasClosingGrouping(']')) {
                        if (!TryReportMisspelledKeyword()) {
                            ReportSyntaxError(
                                "invalid syntax. Perhaps you forgot a comma?");
                        }
                    }
                    Eat(TokenKind.RightBracket);
                } finally {
                    _allowIncomplete = prevAllow;
                }
            }

            var cStart = GetStart();
            var cEnd = GetEnd();

            ParserSink?.MatchPair(
                new SourceSpan(_tokenizer.IndexToLocation(oStart), _tokenizer.IndexToLocation(oEnd)),
                new SourceSpan(_tokenizer.IndexToLocation(cStart), _tokenizer.IndexToLocation(cEnd)),
                grouping
            );

            ret.SetLoc(_globalParent, oStart, cEnd);
            return ret;
        }

        // comp_if: 'if' test_nocond [comp_iter]
        private ComprehensionIf ParseCompIf() {
            Eat(TokenKind.KeywordIf);
            var start = GetStart();
            Expression expr = ParseTestNoCond();
            ComprehensionIf ret = new ComprehensionIf(expr);

            ret.SetLoc(_globalParent, start, GetEnd());
            return ret;
        }

        private Expression MakeTupleOrExpr(List<Expression> l, bool trailingComma) {
            return MakeTupleOrExpr(l, trailingComma, false);
        }

        private Expression MakeTupleOrExpr(List<Expression> l, bool trailingComma, bool expandable) {
            if (l.Count == 1 && !trailingComma) return l[0];

            Expression[] exprs = l.ToArray();
            TupleExpression te = new TupleExpression(expandable && !trailingComma, exprs);
            if (exprs.Length > 0) {
                te.SetLoc(_globalParent, exprs[0].StartIndex, exprs[exprs.Length - 1].EndIndex);
            }
            return te;
        }

        private static bool NeverTestToken(Token t) {
            switch (t.Kind) {
                case TokenKind.AddEqual:
                case TokenKind.SubtractEqual:
                case TokenKind.MultiplyEqual:
                case TokenKind.MatMultEqual:
                case TokenKind.FloorDivideEqual:
                case TokenKind.TrueDivideEqual:
                case TokenKind.ModEqual:
                case TokenKind.BitwiseAndEqual:
                case TokenKind.BitwiseOrEqual:
                case TokenKind.ExclusiveOrEqual:
                case TokenKind.LeftShiftEqual:
                case TokenKind.RightShiftEqual:
                case TokenKind.PowerEqual:

                case TokenKind.Indent:
                case TokenKind.Dedent:
                case TokenKind.NewLine:
                case TokenKind.EndOfFile:
                case TokenKind.Semicolon:

                case TokenKind.Assign:
                case TokenKind.RightBrace:
                case TokenKind.RightBracket:
                case TokenKind.RightParenthesis:

                case TokenKind.Comma:

                case TokenKind.KeywordFor:
                case TokenKind.KeywordIn:
                case TokenKind.KeywordIf:
                    return true;

                default: return false;
            }
        }

        private ClassDefinition CurrentClass {
            get {
                if (_classes != null && _classes.Count > 0) {
                    return _classes.Peek();
                }
                return null;
            }
        }

        private ClassDefinition PopClass() {
            if (_classes != null && _classes.Count > 0) {
                return _classes.Pop();
            }
            return null;
        }

        private void PushClass(ClassDefinition clazz) {
            if (_classes == null) {
                _classes = new Stack<ClassDefinition>();
            }
            _classes.Push(clazz);
        }

        private int CurrentClassDepth => _classes?.Count ?? 0;

        private void RecordFunctionClassDepth(FunctionDefinition function) {
            _functionClassDepth ??= new Dictionary<FunctionDefinition, int>();
            _functionClassDepth[function] = CurrentClassDepth;
        }

        private bool CanAwaitHere(FunctionDefinition function) {
            if (_inAnnotationScope) {
                return false;
            }

            if (function is null) {
                return AllowTopLevelAwait && CurrentClassDepth == 0;
            }

            return function.IsAsync
                && _functionClassDepth is not null
                && _functionClassDepth.TryGetValue(function, out int classDepth)
                && classDepth == CurrentClassDepth;
        }

        private T ParseInAnnotationScope<T>(Func<T> parse) {
            bool previous = _inAnnotationScope;
            _inAnnotationScope = true;
            try {
                return parse();
            } finally {
                _inAnnotationScope = previous;
            }
        }

        private FunctionDefinition CurrentFunction {
            get {
                if (_functions != null && _functions.Count > 0) {
                    return _functions.Peek();
                }
                return null;
            }
        }

        private FunctionDefinition PopFunction() {
            if (_functions != null && _functions.Count > 0) {
                return _functions.Pop();
            }
            return null;
        }

        private void PushFunction(FunctionDefinition function) {
            if (_functions == null) {
                _functions = new Stack<FunctionDefinition>();
            }
            _functions.Push(function);
        }

        private string GetQualifiedName(string name) {
            if (_qualifiedScopes is null || _qualifiedScopes.Count == 0) {
                return name;
            }

            QualifiedScope parent = _qualifiedScopes.Peek();
            return parent.IsFunction
                ? parent.QualName + ".<locals>." + name
                : parent.QualName + "." + name;
        }

        private void PushQualifiedScope(string qualName, bool isFunction) {
            _qualifiedScopes ??= new Stack<QualifiedScope>();
            _qualifiedScopes.Push(new QualifiedScope(qualName, isFunction));
        }

        private void PopQualifiedScope() {
            Debug.Assert(_qualifiedScopes is { Count: > 0 });
            _qualifiedScopes?.Pop();
        }

        private readonly struct QualifiedScope {
            public QualifiedScope(string qualName, bool isFunction) {
                QualName = qualName;
                IsFunction = isFunction;
            }

            public string QualName { get; }
            public bool IsFunction { get; }
        }

        private CallExpression FinishCallExpr(Expression target, IEnumerable<Node> args) {
            List<Expression> posargs = null;
            List<Keyword> kwargs = null;

            if (args is not null) {
                SplitAndValidateArguments(args, out posargs, out kwargs);
            }

            return new CallExpression(target, posargs, kwargs);
        }

        private void SplitAndValidateArguments(IEnumerable<Node> args, out List<Expression> posargs, out List<Keyword> kwargs) {
            bool hasKeyword = false;
            bool hasKeywordUnpacking = false;

            posargs = null;
            kwargs = null;

            foreach (Node arg in args) {
                if (arg is Keyword keyword) {
                    if (keyword.Name is null) {
                        hasKeywordUnpacking = true;
                    } else {
                        hasKeyword = true;
                    }
                    kwargs ??= new List<Keyword>();
                    kwargs.Add(keyword);
                } else if (arg is StarredExpression starredExpression) {
                    if (hasKeywordUnpacking) {
                        ReportSyntaxError(arg.StartIndex, arg.EndIndex, "iterable argument unpacking follows keyword argument unpacking");
                    }
                    posargs ??= new List<Expression>();
                    posargs.Add(starredExpression);
                } else {
                    var expr = (Expression)arg;
                    if (hasKeywordUnpacking) {
                        ReportSyntaxError(arg.StartIndex, arg.EndIndex, "positional argument follows keyword argument unpacking");
                    } else if (hasKeyword) {
                        ReportSyntaxError(arg.StartIndex, arg.EndIndex, "positional argument follows keyword argument");
                    }
                    posargs ??= new List<Expression>();
                    posargs.Add(expr);

                }
            }
        }

        #endregion

        #region IDisposable Members

        public void Dispose() {
            _sourceReader?.Dispose();
        }

        #endregion

        #region Implementation Details

        private PythonAst ParseFileWorker(bool makeModule, bool returnValue) {
            _globalParent = new PythonAst(makeModule, _languageFeatures, false, _context);
            StartParsing();

            List<Statement> l = new List<Statement>();

            //
            // A future statement must appear near the top of the module.
            // The only lines that can appear before a future statement are:
            // - the module docstring (if any),
            // - comments,
            // - blank lines, and
            // - other future statements.
            //

            MaybeEatNewLine();

            if (PeekToken(TokenKind.Constant)) {
                Statement s = ParseStmt();
                l.Add(s);
                _fromFutureAllowed = false;
                if (s is ExpressionStatement es) {
                    if (es.Expression is ConstantExpression ce && ce.Value is string) {
                        // doc string
                        _fromFutureAllowed = true;
                    }
                }
            }

            MaybeEatNewLine();

            // from __future__
            if (_fromFutureAllowed) {
                while (PeekToken(Tokens.KeywordFromToken)) {
                    Statement s = ParseStmt();
                    l.Add(s);
                    if (s is FromImportStatement fis && !fis.IsFromFuture) {
                        // end of from __future__
                        break;
                    }
                }
            }

            // the end of from __future__ sequence
            _fromFutureAllowed = false;

            while (true) {
                if (MaybeEat(TokenKind.EndOfFile)) break;
                if (MaybeEatNewLine()) continue;

                Statement s = ParseStmt();
                l.Add(s);
            }

            Statement[] stmts = l.ToArray();

            if (returnValue && stmts.Length > 0) {
                if (stmts[stmts.Length - 1] is ExpressionStatement exprStmt) {
                    var retStmt = new ReturnStatement(exprStmt.Expression);
                    stmts[stmts.Length - 1] = retStmt;
                    retStmt.SetLoc(_globalParent, exprStmt.Expression.IndexSpan);
                }
            }

            SuiteStatement ret = new SuiteStatement(stmts);
            ret.SetLoc(_globalParent, 0, GetEnd());
            return FinishParsing(ret);
        }

        private Statement InternalParseInteractiveInput(out bool parsingMultiLineCmpdStmt, out bool isEmptyStmt) {
            try {
                Statement s;
                isEmptyStmt = false;
                parsingMultiLineCmpdStmt = false;

                for (int lineStart = 0;
                    lineStart < _sourceCode.Length;) {
                    int lineEnd = _sourceCode.IndexOfAny(
                        new[] { '\r', '\n' },
                        lineStart);
                    if (lineEnd < 0) lineEnd = _sourceCode.Length;
                    int content = lineStart;
                    while (content < lineEnd
                        && _sourceCode[content] is ' ' or '\t') {
                        content++;
                    }
                    if (content < lineEnd) {
                        if (content > lineStart) {
                            ReportSyntaxError(
                                content,
                                content + 1,
                                "unexpected indent",
                                ErrorCodes.IndentationError);
                            return ErrorStmt();
                        }
                        break;
                    }
                    lineStart = lineEnd;
                    if (lineStart < _sourceCode.Length
                        && _sourceCode[lineStart] == '\r') {
                        lineStart++;
                    }
                    if (lineStart < _sourceCode.Length
                        && _sourceCode[lineStart] == '\n') {
                        lineStart++;
                    }
                }

                while (MaybeEatNewLine()) {
                }
                if (PeekToken().Kind == TokenKind.EndOfFile) {
                    if (_tokenizer.EndContinues) {
                        parsingMultiLineCmpdStmt = true;
                        _errorCode = ErrorCodes.IncompleteStatement;
                    } else {
                        isEmptyStmt = true;
                    }
                    return null;
                }

                SourceLocation firstToken = _tokenizer.IndexToLocation(
                    GetStart());
                if (firstToken.Column > 1) {
                    ReportSyntaxError(
                        GetStart(),
                        GetEnd(),
                        "unexpected indent",
                        ErrorCodes.IndentationError);
                    NextToken();
                    return ErrorStmt();
                }

                switch (PeekToken().Kind) {
                    case TokenKind.Indent:
                        ReportSyntaxError(
                            GetStart(),
                            GetEnd(),
                            "unexpected indent",
                            ErrorCodes.IndentationError);
                        NextToken();
                        s = ErrorStmt();
                        break;

                    case TokenKind.NewLine:
                        MaybeEatNewLine();
                        Eat(TokenKind.EndOfFile);
                        if (_tokenizer.EndContinues) {
                            parsingMultiLineCmpdStmt = true;
                            _errorCode = ErrorCodes.IncompleteStatement;
                        } else {
                            isEmptyStmt = true;
                        }
                        return null;

                    case TokenKind.KeywordAsync:
                        parsingMultiLineCmpdStmt = true;
                        s = ParseAsyncStmt(onlyAllowDef: false);
                        EatEndOfInput();
                        break;

                    case TokenKind.KeywordIf:
                    case TokenKind.KeywordWhile:
                    case TokenKind.KeywordFor:
                    case TokenKind.KeywordTry:
                    case TokenKind.At:
                    case TokenKind.KeywordDef:
                    case TokenKind.KeywordClass:
                    case TokenKind.KeywordWith:
                        parsingMultiLineCmpdStmt = true;
                        s = ParseStmt();
                        EatEndOfInput();
                        break;

                    default:
                        if (IsMatchStatementStart()
                            || IsLooseMatchStatementStart()) {
                            s = ParseMatchStmt();
                            EatEndOfInput();
                            break;
                        }
                        //  parseSimpleStmt takes care of one or more simple_stmts and the Newline
                        s = ParseSimpleStmt();
                        MaybeEatNewLine();
                        Eat(TokenKind.EndOfFile);
                        break;
                }
                return s;
            } catch (DecoderFallbackException dfe) {
                throw BadSourceError(dfe);
            }
        }

        private Expression ParseTestListAsExpression() {
            StartParsing();

            // skip leading blank lines and comments
            MaybeEatNewLine();

            Expression expression = ParseTestList();
            EatEndOfInput();
            return expression;
        }

        /// <summary>
        /// Maybe eats a new line token returning true if the token was
        /// eaten.
        ///
        /// Python always tokenizes to have only 1  new line character in a
        /// row.  But we also craete NLToken's and ignore them except for
        /// error reporting purposes.  This gives us the same errors as
        /// CPython and also matches the behavior of the standard library
        /// tokenize module.  This function eats any present NL tokens and throws
        /// them away.
        /// </summary>
        private bool MaybeEatNewLine() {
            if (MaybeEat(TokenKind.NewLine)) {
                while (MaybeEat(TokenKind.NLToken)) ;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Eats a new line token throwing if the next token isn't a new line.
        ///
        /// Python always tokenizes to have only 1  new line character in a
        /// row.  But we also craete NLToken's and ignore them except for
        /// error reporting purposes.  This gives us the same errors as
        /// CPython and also matches the behavior of the standard library
        /// tokenize module.  This function eats any present NL tokens and throws
        /// them away.
        /// </summary>
        private bool EatNewLine() {
            bool res = Eat(TokenKind.NewLine);
            while (MaybeEat(TokenKind.NLToken)) ;
            return res;
        }

        private Token EatEndOfInput() {
            while (MaybeEatNewLine() || MaybeEat(TokenKind.Dedent)) {
                ;
            }

            Token t = NextToken();
            if (t.Kind != TokenKind.EndOfFile) {
                ReportSyntaxError(_token);
            }
            return t;
        }

        private Exception/*!*/ BadSourceError(DecoderFallbackException dfe) {
            if (_sourceReader.BaseReader is StreamReader sr && sr.BaseStream.CanSeek) {
                // TODO: Convert exception index to proper SourceLocation
            }
            // BUG: We have some weird stream and we can't accurately track the
            // position where the exception came from.  There are too many levels
            // of buffering below us to re-wind and calculate the actual line number, so
            // we'll give the last line number the tokenizer was at.
            int lineNum = _tokenizer.CurrentPosition.Line;

            string message;

            if (_sourceReader.Encoding == null) {
                // BUG: source reader reads from a text source so no DecoderFallbackException can originate from there
                message = "encoding problem";

            } else if (dfe.BytesUnknown != null && dfe.BytesUnknown.Length > 0) {

                if (_sourceUnit.LanguageContext is PythonContext pc && ReferenceEquals(_sourceReader.Encoding, pc.DefaultEncoding)) {
                    // more specific error message if default encoding is used
                    message = string.Format("Non-UTF-8 code starting with '\\x{0:x2}' in file {1} on line {2}, but no encoding declared; see http://python.org/dev/peps/pep-0263/ for details",
                        dfe.BytesUnknown[0],
                        _sourceUnit.Path,
                        lineNum
                    );
                } else {
                    // standard message
                    int cp = _sourceReader.Encoding.CodePage;
                    message = string.Format("{0}'{1}' codec can't decode byte 0x{2:x2} in position {3}: {4}",
                        cp == 65001 || cp == 1200 || cp == 1201 || cp == 12000 || cp == 12001 ? "(unicode error) " : string.Empty,
                        StringOps.GetEncodingName(_sourceReader.Encoding, normalize: false),
                        dfe.BytesUnknown[0],
                        dfe.Index,
                        dfe.Message
                    );
                }

            } else if (!string.IsNullOrEmpty(dfe.Message)) {
                message = string.Format("encoding problem: {0}: {1}",
                    StringOps.GetEncodingName(_sourceReader.Encoding),
                    dfe.Message
                );

            } else {
                message = string.Format("encoding problem: {0}",
                    StringOps.GetEncodingName(_sourceReader.Encoding)
                );
            }

            return PythonOps.BadSourceEncodingError(message, lineNum, _sourceUnit.Path);
        }

        private bool GeneratorStop => (_languageFeatures & ModuleOptions.GeneratorStop) == ModuleOptions.GeneratorStop;

        private void CheckReservedBinding(string name) {
            if (name == "__debug__") {
                ReportSyntaxError("cannot assign to __debug__");
            }
        }

        private static string FormatAssignmentError(
            Expression expression,
            string error) {
            if (error == "cannot assign to yield expression") {
                return "assignment to yield expression not possible";
            }
            if (error is "cannot assign to __debug__"
                or "cannot delete __debug__") {
                return error;
            }
            if (expression is GeneratorExpression
                or ConditionalExpression) {
                return error;
            }
            if (expression is SetExpression) {
                return "cannot assign to set display here. Maybe you meant '==' instead of '='?";
            }
            if (expression is DictionaryExpression) {
                return "cannot assign to dict literal here. Maybe you meant '==' instead of '='?";
            }
            if (expression is JoinedStringExpression) {
                return "cannot assign to f-string expression here. Maybe you meant '==' instead of '='?";
            }
            if (expression is TemplateStringExpression) {
                return "cannot assign to t-string expression here. Maybe you meant '==' instead of '='?";
            }
            if (expression is SequenceExpression) {
                return error == "cannot assign to operator"
                    ? "cannot assign to expression"
                    : error;
            }
            if (expression is ConstantExpression constant) {
                if (constant.Value is null) {
                    return "cannot assign to None";
                }
                if (constant.Value is bool value) {
                    return value
                        ? "cannot assign to True"
                        : "cannot assign to False";
                }
                if (ReferenceEquals(
                        constant.Value,
                        PythonOps.Ellipsis)) {
                    return "cannot assign to ellipsis here. Maybe you meant '==' instead of '='?";
                }
            }
            if (error == "cannot assign to operator") {
                error = "cannot assign to expression";
            } else if (error == "cannot assign to conditional expression") {
                error = "cannot assign to conditional";
            }
            return error + " here. Maybe you meant '==' instead of '='?";
        }

        private void ValidateAssignmentTarget(Expression target) {
            if (target.CheckAssign() is { } error) {
                if (error == "cannot assign to operator") {
                    error = "cannot assign to expression";
                } else if (error == "cannot assign to conditional expression") {
                    error = "cannot assign to conditional";
                }
                ReportSyntaxError(
                    target.StartIndex,
                    target.EndIndex,
                    error,
                    ErrorCodes.SyntaxError | ErrorCodes.NoCaret);
            }
        }

        private void ReportUnexpectedConditionAssignment(
            Expression condition) {
            if (!PeekToken(TokenKind.Assign)) {
                return;
            }
            string message = condition switch {
                MemberExpression
                    => "cannot assign to attribute here. Maybe you meant '==' instead of '='?",
                IndexExpression
                    => "cannot assign to subscript here. Maybe you meant '==' instead of '='?",
                _ => "invalid syntax. Maybe you meant '==' or ':=' instead of '='?",
            };
            ReportSyntaxError(
                condition.StartIndex,
                condition.EndIndex,
                message);
        }

        private static string FormatAugmentedAssignmentError(
            Expression expression,
            string error) {
            if (expression is ConstantExpression {
                    Value: null
                }) {
                return "'None' is an illegal expression for augmented assignment";
            }
            if (expression is GeneratorExpression) {
                return "'generator expression' is an illegal expression for augmented assignment";
            }
            if (expression is Comprehension comprehension) {
                return $"'{comprehension.NodeName}' is an illegal expression for augmented assignment";
            }
            if (expression is CallExpression) {
                return "'function call' is an illegal expression for augmented assignment";
            }
            return error;
        }

        private void StartParsing() {
            if (_parsingStarted)
                throw new InvalidOperationException("Parsing already started. Use Restart to start again.");

            _parsingStarted = true;

            _sourceCode ??= SourceCodeCache.GetValue(
                _sourceUnit,
                static sourceUnit => sourceUnit.GetCode());
            _sourceCodeContainsDollar = _sourceCode.Contains('$');
            FetchLookahead();
        }

        private int GetEnd() {
            Debug.Assert(_token.Token != null, "No token fetched");
            return _token.Span.End;
        }

        private int GetStart() {
            Debug.Assert(_token.Token != null, "No token fetched");
            return _token.Span.Start;
        }

        private SourceSpan GetSourceSpan() {
            Debug.Assert(_token.Token != null, "No token fetched");
            return new SourceSpan(
                _tokenizer.IndexToLocation(GetStart()),
                _tokenizer.IndexToLocation(GetEnd())
            );
        }

        private Token NextToken() {
            _token = _lookahead;
            FetchLookahead();
            return _token.Token;
        }

        private Token PeekToken() {
            return _lookahead.Token;
        }

        private void FetchLookahead() {
            _lookahead = _bufferedLookahead.Count > 0
                ? _bufferedLookahead.Dequeue()
                : new TokenWithSpan(_tokenizer.GetNextToken(), _tokenizer.TokenSpan);
        }

        private TokenWithSpan PeekLookahead(int offset) {
            Debug.Assert(offset >= 0);
            if (offset == 0) {
                return _lookahead;
            }

            while (_bufferedLookahead.Count < offset) {
                _bufferedLookahead.Enqueue(new TokenWithSpan(_tokenizer.GetNextToken(), _tokenizer.TokenSpan));
            }

            int index = 0;
            foreach (TokenWithSpan token in _bufferedLookahead) {
                if (index++ == offset - 1) {
                    return token;
                }
            }

            throw new InvalidOperationException("Lookahead buffer is shorter than requested.");
        }

        private bool PeekToken(TokenKind kind) {
            return PeekToken().Kind == kind;
        }

        private bool PeekToken(Token check) {
            return PeekToken() == check;
        }

        private bool Eat(TokenKind kind) {
            Token next = PeekToken();
            if (next.Kind != kind) {
                if (kind is TokenKind.RightParenthesis
                        or TokenKind.RightBracket
                        or TokenKind.RightBrace
                    && next.Kind == TokenKind.Assign) {
                    ReportSyntaxError(
                        "invalid syntax. Maybe you meant '==' or ':=' instead of '='?");
                } else if (kind is TokenKind.RightParenthesis
                        or TokenKind.RightBracket
                        or TokenKind.RightBrace
                    && _tokenizer.UnclosedGrouping is { } open
                    && IsMatchingGrouping(open, kind)) {
                    if (TryFindMismatchedGroupingClose(
                            open,
                            out char close)) {
                        ReportSyntaxError(
                            $"closing parenthesis '{close}' does not match opening parenthesis '{open}'");
                    } else if (HasClosingGrouping(
                            GetMatchingClose(open))
                        && (next.Kind == TokenKind.Comma
                            || CanStartExpression(next))) {
                        ReportSyntaxError(
                            "invalid syntax. Perhaps you forgot a comma?");
                    } else {
                        ReportSyntaxError($"'{open}' was never closed");
                    }
                } else {
                    ReportSyntaxError(_lookahead);
                }
                return false;
            } else {
                NextToken();
                return true;
            }
        }

        private static bool IsMatchingGrouping(
            char open,
            TokenKind close) {
            return open switch {
                '(' => close == TokenKind.RightParenthesis,
                '[' => close == TokenKind.RightBracket,
                _ => close == TokenKind.RightBrace,
            };
        }

        private static char GetMatchingClose(char open) {
            return open switch {
                '(' => ')',
                '[' => ']',
                _ => '}',
            };
        }

        private static bool CanStartExpression(Token token) {
            return token.Kind is TokenKind.Name
                or TokenKind.Constant
                or TokenKind.LeftParenthesis
                or TokenKind.LeftBracket
                or TokenKind.LeftBrace
                or TokenKind.Add
                or TokenKind.Subtract
                or TokenKind.Twiddle
                or TokenKind.KeywordNot;
        }

        private bool TryFindMismatchedGroupingClose(
            char open,
            out char close) {
            char expected = open switch {
                '(' => ')',
                '[' => ']',
                _ => '}',
            };
            int index = _lookahead.Span.End;
            while (index < _sourceCode.Length) {
                char current = _sourceCode[index++];
                if (current is ')' or ']' or '}') {
                    if (current != expected) {
                        close = current;
                        return true;
                    }
                    break;
                }
            }
            close = default;
            return false;
        }

        private bool EatNoEof(TokenKind kind) {
            Token next = PeekToken();
            if (next.Kind != kind) {
                ReportSyntaxError(_lookahead.Token, _lookahead.Span, ErrorCodes.SyntaxError, false);
                return false;
            }
            NextToken();
            return true;
        }

        private bool MaybeEat(TokenKind kind) {
            if (PeekToken().Kind == kind) {
                NextToken();
                return true;
            } else {
                return false;
            }
        }

        private class TokenizerErrorSink : ErrorSink {
            private readonly Parser _parser;

            public TokenizerErrorSink(Parser parser) {
                Assert.NotNull(parser);
                _parser = parser;
            }

            public override void Add(SourceUnit sourceUnit, string message, SourceSpan span, int errorCode, Severity severity) {
                if (_parser._errorCode == 0 && (severity == Severity.Error || severity == Severity.FatalError)) {
                    _parser._errorCode = errorCode;
                }
                _parser.ErrorSink.Add(sourceUnit, message, span, errorCode, severity);
            }
        }

        #endregion
    }
}
