# Contributing a patch

The steps to contribute a change are:

1. Fork the IronPython3 repository. For more information see [Getting the Sources](https://github.com/IronLanguages/ironpython3/wiki/Getting-the-sources).
2. Build the repository. For more information see [Building](https://github.com/IronLanguages/ironpython3/wiki/Building).
3. Make your changes on your machine, run the checks below, and commit your changes. For more information see [Modifying the Sources](https://github.com/IronLanguages/ironpython3/wiki/Modifying-the-sources).
4. Push the commits to your fork. This way your name will be the author of the commit in the main IronPython3 tree (once the commits are pulled into the main tree).
5. Create a pull request on Github, this will initiate a code review and CLA signing request
6. The IronPython team will review, and possibly request changes, to your PR
7. Once all comments/questions/concerns have been addressed, your PR will be merged.

Also, [Collaborative Github Workflow](http://www.eqqon.com/index.php/Collaborative_Github_Workflow) has a very good description of the workflow and tips and tricks when contributing to a project hosted on GitHub.

## CI checks

Pushes to main and pull requests run four jobs across Windows and Linux x64
on .NET 10 and 11. To reproduce one job, run from the checkout root with
both submodules initialized.

```powershell
./make.ps1
./make.ps1 -frameworks net10.0 test-cs
./make.ps1 -frameworks net10.0 test-ironpython
./eng/scripts/test-core-library.ps1 -Framework net10.0
./eng/scripts/test-engine-load.ps1 -Framework net10.0
```

Tag pushes build packages and run focused checks on five platforms. Use
**Full CPython compatibility** in Actions for the pinned upstream test
suite and **Performance comparison** for cross-version benchmarks.
[Engine retention](tests/IronPython.Stress/README.md) runs weekly and on demand.

# Ideas for contributions

This branch is migrating directly to CPython 3.15.2 semantics. The active work
plan and acceptance criteria are tracked in:

- [OpenSpec proposal](openspec/changes/python-315-support/proposal.md)
- [OpenSpec design](openspec/changes/python-315-support/design.md)
- [Implementation tasks](openspec/changes/python-315-support/tasks.md)

The historical Python 3.4-3.6 checklists remain available for lineage:

* [What's New In Python 3.0](WhatsNewInPython30.md)
* [What's New In Python 3.1](WhatsNewInPython31.md)
* [What's New In Python 3.2](WhatsNewInPython32.md)
* [What's New In Python 3.3](WhatsNewInPython33.md)
* [What's New In Python 3.4](WhatsNewInPython34.md)
* [What's New In Python 3.5](WhatsNewInPython35.md)

Suggestions for first time contributors:

* Updating documentation (such as checking off completed features in the above lists).
* Trying out failing tests to identify and/or fix the cause of the failures.
* [List of good first issues](https://github.com/IronLanguages/ironpython3/issues?q=is%3Aissue+is%3Aopen+label%3A%22good+first+issue%22).
