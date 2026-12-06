// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the Apache 2.0 License.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Generic;
using System.Dynamic;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

using Microsoft.Scripting;
using Microsoft.Scripting.Runtime;
using Microsoft.Scripting.Utils;

using IronPython.Runtime.Binding;
using IronPython.Runtime.Exceptions;
using IronPython.Runtime.Operations;
using IronPython.Runtime.Types;

namespace IronPython.Runtime {
#nullable enable
#pragma warning disable IPY01
    public abstract class MethodDescriptorBase : PythonTypeSlot, IDynamicMetaObjectProvider, IPythonExpandable, ICodeFormattable {
        private readonly PythonDictionary _customAttributes = new();

        protected MethodDescriptorBase(CodeContext context, object func) {
            _context = context;
            _func = func;
            InitializeMetadata();
        }

        internal object _func;
        private protected readonly CodeContext _context;

        private void InitializeMetadata() {
            CopyFunctionAttribute("__module__");
            CopyFunctionAttribute("__name__");
            CopyFunctionAttribute("__qualname__");
            CopyFunctionAttribute("__doc__");
        }

        private void CopyFunctionAttribute(string name) {
            if (PythonOps.TryGetBoundAttr(_func, name, out object? value)) {
                EnsureCustomAttributes()[name] = value;
            }
        }

        private object? GetFunctionAttribute(string name, bool cache) {
            if (_customAttributes.TryGetValue(name, out object? value)) {
                return value;
            }

            if (!PythonOps.TryGetBoundAttr(_func, name, out value)) {
                throw PythonOps.AttributeError("'{0}' object has no attribute '{1}'",
                    PythonOps.GetPythonTypeName(this), name);
            }

            if (cache) {
                _customAttributes[name] = value;
            }
            return value;
        }

        private void SetFunctionAttribute(string name, object? value) {
            EnsureCustomAttributes()[name] = value;
        }

        public object? __wrapped__ => _func;

        public object? __module__ {
            get => GetFunctionAttribute("__module__", cache: false);
            set => SetFunctionAttribute("__module__", value);
        }

        public object? __name__ {
            get => GetFunctionAttribute("__name__", cache: false);
            set => SetFunctionAttribute("__name__", value);
        }

        public object? __qualname__ {
            get => GetFunctionAttribute("__qualname__", cache: false);
            set => SetFunctionAttribute("__qualname__", value);
        }

        public object? __doc__ {
            get => GetFunctionAttribute("__doc__", cache: false);
            set => SetFunctionAttribute("__doc__", value);
        }

        public object? __annotations__ {
            get => GetFunctionAttribute("__annotations__", cache: true);
            set => SetFunctionAttribute("__annotations__", value);
        }

        public object? __annotate__ {
            get => GetFunctionAttribute("__annotate__", cache: true);
            set => SetFunctionAttribute("__annotate__", value);
        }

        public PythonDictionary __dict__ => EnsureCustomAttributes();

        private PythonDictionary EnsureCustomAttributes() {
            return _customAttributes;
        }

        IDictionary<object, object> IPythonExpandable._ensureCustomAttributes() => EnsureCustomAttributes();

        IDictionary<object, object> IPythonExpandable._customAttributes => _customAttributes;

        CodeContext IPythonExpandable._context => _context;

        DynamicMetaObject IDynamicMetaObjectProvider.GetMetaObject(Expression parameter) {
            return GetMetaObjectCore(parameter);
        }

        protected abstract DynamicMetaObject GetMetaObjectCore(Expression parameter);

        public string __repr__(CodeContext context) {
            return $"<{PythonOps.GetPythonTypeName(this)}({PythonOps.Repr(context, _func)})>";
        }
    }

    [PythonType]
    public class staticmethod : MethodDescriptorBase {

        public staticmethod(CodeContext/*!*/ context, object func) : base(context, func) {
        }

        public void __init__(CodeContext/*!*/ context, object func) {
            _func = func;
        }

        internal override bool TryGetValue(CodeContext context, object instance, PythonType owner, out object value) {
            value = __get__(instance, owner);
            return true;
        }

        internal override bool GetAlwaysSucceeds {
            get {
                return true;
            }
        }

        public object __func__ {
            get {
                return _func;
            }
        }

        public object __call__(
            CodeContext context,
            [NotNone] params object[] args) {
            return PythonCalls.Call(context, _func, args)!;
        }

        public object __call__(
            CodeContext context,
            [ParamDictionary] IDictionary<object, object> kwargs,
            [NotNone] params object[] args) {
            return PythonCalls.CallWithKeywordArgs(
                context,
                _func,
                args,
                kwargs)!;
        }

        public bool __isabstractmethod__ {
            get {
                object? isabstract;
                if (PythonOps.TryGetBoundAttr(_func, "__isabstractmethod__", out isabstract)) {
                    return PythonOps.IsTrue(isabstract);
                }
                return false;
            }
        }

        #region IDescriptor Members

        public object __get__(object? instance) { return __get__(instance, null); }

        public object __get__(object? instance, object? owner) {
            return _func;
        }

        protected override DynamicMetaObject GetMetaObjectCore(Expression parameter) {
            return new MetaExpandable<staticmethod>(parameter, this);
        }

        #endregion
    }

    [PythonType]
    public class classmethod : MethodDescriptorBase {

        public classmethod(CodeContext/*!*/ context, object func) : base(context, func) {
        }

        public void __init__(CodeContext/*!*/ context, object func) {
            _func = func;
        }

        internal override bool TryGetValue(CodeContext context, object instance, PythonType owner, out object value) {
            value = __get__(instance, owner);
            return true;
        }

        internal override bool GetAlwaysSucceeds => true;

        public object __func__ => _func;

        public bool __isabstractmethod__ {
            get {
                if (PythonOps.TryGetBoundAttr(_func, "__isabstractmethod__", out object? isabstract)) {
                    return PythonOps.IsTrue(isabstract);
                }
                return false;
            }
        }

        #region IDescriptor Members

        public object __get__(object? instance, object? owner = null) {
            if (owner == null) {
                if (instance == null) throw PythonOps.TypeError("__get__(None, None) is invalid");

                if (instance is int) {
                    // IronPython uses Int32 objects as "int" for performance reasons (GH #52)
                    owner = TypeCache.BigInteger;
                } else {
                    owner = DynamicHelpers.GetPythonType(instance);
                }
            }
            return new Method(_func, owner);
        }

        protected override DynamicMetaObject GetMetaObjectCore(Expression parameter) {
            return new MetaExpandable<classmethod>(parameter, this);
        }

        #endregion
    }
#pragma warning restore IPY01
#nullable restore

    [PythonType("property")]
    public class PythonProperty : PythonTypeDataSlot {
        private object _fget, _fset, _fdel, _doc;
        private object _name;
        private bool _getterDoc;
        private bool _hasName;

        public PythonProperty() { }

        public PythonProperty([NotNone] params object[] args) { }

        public PythonProperty([ParamDictionary] IDictionary<object, object> dict, [NotNone] params object[] args) { }

        public void __init__(object fget = null, object fset = null, object fdel = null, object doc = null) {
            _fget = fget; _fset = fset; _fdel = fdel; _doc = doc;
            _name = null;
            _hasName = false;
            _getterDoc = false;

            object propertyDoc = doc;
            if (propertyDoc is null
                && _fget is not null
                && PythonOps.TryGetBoundAttr(
                    DefaultContext.Default,
                    _fget,
                    "__doc__",
                    out object getterDoc)
                && getterDoc is not null) {
                propertyDoc = getterDoc;
                _getterDoc = true;
            }

            if (GetType() == typeof(PythonProperty)) {
                _doc = propertyDoc;
            } else {
                // Property subclasses may override their class-level __doc__.
                // CPython stores the instance documentation in the subclass
                // dictionary or its explicit __doc__ slot.
                try {
                    PythonOps.SetAttr(
                        DefaultContext.Default,
                        this,
                        "__doc__",
                        propertyDoc);
                } catch (AttributeErrorException) when (!_getterDoc) {
                    // Historical behavior: an explicit property doc that
                    // cannot be stored on a slotted subclass is discarded.
                }
            }
        }

        internal override bool TryGetValue(CodeContext context, object instance, PythonType owner, out object value) {
            value = __get__(context, instance, owner);
            return true;
        }

        internal override bool GetAlwaysSucceeds {
            get {
                return true;
            }
        }

        internal override bool TrySetValue(CodeContext context, object instance, PythonType owner, object value) {
            if (instance == null) {
                return false;
            }
            __set__(context, instance, value);
            return true;
        }

        internal override bool TryDeleteValue(CodeContext context, object instance, PythonType owner) {
            if (instance == null) {
                return false;
            } 
            __delete__(context, instance);
            return true;
        }

        public bool __isabstractmethod__ {
            get {
                object isabstract;
                if (PythonOps.TryGetBoundAttr(_fget, "__isabstractmethod__", out isabstract)) {
                    return PythonOps.IsTrue(isabstract);
                } else if(PythonOps.TryGetBoundAttr(_fset, "__isabstractmethod__", out isabstract)) {
                    return PythonOps.IsTrue(isabstract);
                } else if(PythonOps.TryGetBoundAttr(_fdel, "__isabstractmethod__", out isabstract)) {
                    return PythonOps.IsTrue(isabstract);
                }
                return false;
            }
        }

        [SpecialName, PropertyMethod, WrapperDescriptor]
        public static object Get__doc__(CodeContext context, PythonProperty self) {
            return self._doc;
        }

        [SpecialName, PropertyMethod, WrapperDescriptor]
        public static void Set__doc__(PythonProperty self, object value) {
            self._doc = value;
        }

        [SpecialName, PropertyMethod, WrapperDescriptor]
        public static object Get__name__(CodeContext context, PythonProperty self) {
            if (self._hasName) {
                return self._name;
            }
            if (self._fget is not null
                && PythonOps.TryGetBoundAttr(
                    context,
                    self._fget,
                    "__name__",
                    out object name)) {
                return name;
            }
            throw PythonOps.AttributeError(
                "'property' object has no attribute '__name__'");
        }

        [SpecialName, PropertyMethod, WrapperDescriptor]
        public static void Set__name__(PythonProperty self, object value) {
            self._name = value;
            self._hasName = true;
        }

        public void __set_name__(CodeContext context, [NotNone] params object[] args) {
            if (args.Length != 2) {
                throw PythonOps.TypeError(
                    "__set_name__() takes 2 positional arguments but {0} were given",
                    args.Length);
            }
            _name = args[1];
            _hasName = true;
        }

        public object fdel {
            get { return _fdel; }
            set {
                throw PythonOps.AttributeError("readonly attribute");
            }
        }

        public object fset {
            get { return _fset; }
            set {
                throw PythonOps.AttributeError("readonly attribute");
            }
        }

        public object fget {
            get { return _fget; }
            set {
                throw PythonOps.AttributeError("readonly attribute");
            }
        }

        public override object __get__(CodeContext/*!*/ context, object instance, object owner=null) {
            if (instance == null) {
                return this;
            } else if (fget != null) {
                var site = context.LanguageContext.PropertyGetSite;

                return site.Target(site, context, fget, instance);
            }
            throw PropertyDescriptorError(context, instance, "getter");
        }

        public override void __set__(CodeContext/*!*/ context, object instance, object value) {
            if (fset != null) {
                var site = context.LanguageContext.PropertySetSite;

                site.Target(site, context, fset, instance, value);
            } else {
                throw PropertyDescriptorError(context, instance, "setter");
            }
        }

        public override void __delete__(CodeContext/*!*/ context, object instance) {
            if (fdel != null) {
                var site = context.LanguageContext.PropertyDeleteSite;

                site.Target(site, context, fdel, instance);
            } else {
                throw PropertyDescriptorError(context, instance, "deleter");
            }
        }

        public PythonProperty getter(object fget) {
            PythonProperty res = new PythonProperty();
            res.__init__(fget, _fset, _fdel, GetterCopyDoc(fget));
            res._name = _name;
            res._hasName = _hasName;
            return res;
        }

        public PythonProperty setter(object fset) {
            PythonProperty res = new PythonProperty();
            res.__init__(_fget, fset, _fdel, GetterCopyDoc(_fget));
            res._name = _name;
            res._hasName = _hasName;
            return res;
        }

        public PythonProperty deleter(object fdel) {
            PythonProperty res = new PythonProperty();
            res.__init__(_fget, _fset, fdel, GetterCopyDoc(_fget));
            res._name = _name;
            res._hasName = _hasName;
            return res;
        }

        private object GetterCopyDoc(object getter) {
            if (_getterDoc && getter is not null) {
                return null;
            }
            return _doc;
        }

        internal Exception PropertyDescriptorError(
            CodeContext context,
            object instance,
            string accessor) {
            object name = null;
            if (_name is not null) {
                name = _name;
            } else if (_fget is not null) {
                PythonOps.TryGetBoundAttr(context, _fget, "__name__", out name);
            }

            string owner = PythonOps.Repr(
                context,
                DynamicHelpers.GetPythonType(instance).QualName);
            if (name is not null) {
                return PythonOps.AttributeError(
                    "property {0} of {1} object has no {2}",
                    PythonOps.Repr(context, name),
                    owner,
                    accessor);
            }
            return PythonOps.AttributeError(
                "property of {0} object has no {1}",
                owner,
                accessor);
        }
    }

}
