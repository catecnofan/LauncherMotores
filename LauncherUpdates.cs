using Velopack;
using Velopack.Sources;

namespace LauncherMotores;

static class LauncherUpdates
{
    public static UpdateManager CreateManager() => new(
        new GithubSource("https://github.com/catecnofan/LauncherMotores", null, false));
}
