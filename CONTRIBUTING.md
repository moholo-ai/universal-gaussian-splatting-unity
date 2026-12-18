# Contributing

Use a small synthetic scene to reproduce a problem. Include the Unity version,
render pipeline, operating system, graphics API and file format in the issue.
Please report security problems [privately](SECURITY.md).

For changes to the readers, add a regression test in `tests/host`. Run
`dotnet run --project tests/host -c Release` with the .NET 8 SDK from the
repository root. No Unity installation is needed for these tests.

For editor or rendering changes, install the package from disk in a Unity 6
project. Import Quick Start, check the prefab in the Scene view and in Play
mode, then run a player build. Include the pipeline, device and result in
your pull request. Keep existing Unity GUIDs stable and include a .meta for
each new asset. Only submit work you can share under the project [license](LICENSE).
