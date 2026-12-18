using Rf4Hub;
using static Rf4Hub.Guard;
using static Scenarios;
using static System.IO.Path;

internal sealed partial class Offline
{
    private void CheckHomeSelection()
    {
        var path = Combine(temp, "existing-only");
        Fails(() => { using var _ = new Vault(path, existingOnly: true); }, "opening a missing library does not create one");
        Expect(!Directory.Exists(path), "missing path untouched");
        Directory.CreateDirectory(path);
        File.WriteAllText(Combine(path, ".hub"), "RF4 Hub workspace 1");
        Fails(() => { using var _ = new Vault(path, existingOnly: true); }, "incomplete library cannot become an empty one");
        Expect(!File.Exists(Combine(path, "library.json")), "missing library index not replaced");
        string first, second;
        using (var v = new Vault(path))
        {
            var settings = Prepare(v);
            first = v.Create("First", 1, settings, new()).Id;
            second = v.Create("Second", 2, settings, new()).Id;
            Expect(v.State.SelectedWorldId == second, "new game is selected at commit time");
            v.EditWorld(second, "Second", 2, true, false);
            v.SelectWorld(first);
            v.SelectWorld(first);
            Fails(() => v.SelectWorld(NewId()), "unknown selection cannot override the saved choice");
        }
        using (var v = new Vault(path, existingOnly: true))
        {
            Expect(v.State.SelectedWorldId == first && v.State.World(second).Pinned && v.State.Worlds.Count == 2,
                "reopen library with the chosen unpinned game and both saves separate");
            v.EditWorld(first, "First", 1, false, true);
            Fails(() => v.SelectWorld(first), "archived games cannot be selected for play");
            Expect(v.State.SelectedWorldId == null, "archive clears the selected game");
            v.SelectWorld(second);
            v.RemoveWorld(second, "Second", new());
            Expect(v.State.SelectedWorldId == null, "removing a game clears its selection");
        }
    }
}
