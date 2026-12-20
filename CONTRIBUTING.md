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

## Test documentation examples

Edit guides in `docs/` and run `python3 tools/sync_docs.py` to refresh the copies in the Unity package. Edit the package reference in `Documentation~/index.md` directly. The guides, tutorial images, transparency examples and measurement tables ship with the package. Large benchmark recordings and repository tools are linked online.

Run `python3 tests/docs/tutorial.py` from the repository root with Python 3.9+ and .NET 8. The test generates a temporary reader from the [format tutorial](docs/FORMAT-TUTORIAL.md), loads its data, checks invalid inputs and exercises the [sequence](docs/SOURCES.md#play-a-sequence) and [in-memory](docs/PLUGINS.md#storage-and-network-access) examples. Keep the examples in sync with the tests.

To check the Unity-specific controller, follow the [first project](docs/TUTORIAL.md) and [runtime controller](docs/RUNTIME.md) instructions in a clean project. Verify a stripped player with no reference from scene scripts to the extension assembly. Check the knot count, two distinct poses, final index, rewind, unload and the Beads heart.
