using Shouldly;
using System.Text;
using Ignis.Plugins.Sdk;

namespace Ignis.Plugin.Clipboard.Tests;

public sealed class RecordingLogger : IPluginLogger
{
    public List<string> Lines { get; } = [];
    public void Debug(string message) => Lines.Add(message);
    public void Info(string message) => Lines.Add(message);
    public void Warn(string message, Exception? exception = null) => Lines.Add(message + exception?.Message);
    public void Error(string message, Exception? exception = null) => Lines.Add(message + exception?.Message);
}

public sealed class HistoryStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ignis-clip-" + Guid.NewGuid().ToString("N"));
    private readonly RecordingLogger _log = new();

    public HistoryStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, true);

    private HistoryStore Store() => new(_dir, _log, TimeSpan.FromMilliseconds(5));

    private static ClipboardItem[] Items() =>
    [
        new("a", "secret-alpha ünï", new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero)),
        new("b", "secret-beta", new DateTimeOffset(2026, 12, 2, 11, 30, 5, TimeSpan.FromHours(1))),
        new("c", "secret-gamma\nline two", new DateTimeOffset(2026, 12, 3, 12, 0, 0, TimeSpan.Zero)),
    ];

    [Fact]
    public void A_missing_file_loads_as_empty() => Store().Load().ShouldBeEmpty();

    [Fact]
    public void Three_items_round_trip()
    {
        var items = Items();
        Store().Save(items);
        var loaded = Store().Load();
        loaded.ShouldBe(items);
    }

    [Fact]
    public void The_file_does_not_contain_the_text()
    {
        Store().Save(Items());
        var bytes = File.ReadAllBytes(Path.Combine(_dir, "history.dat"));
        foreach (var item in Items())
        {
            Contains(bytes, Encoding.UTF8.GetBytes(item.Text)).ShouldBeFalse();
            Contains(bytes, Encoding.Unicode.GetBytes(item.Text)).ShouldBeFalse();
        }
    }

    [Fact]
    public void Random_bytes_load_as_empty_and_are_renamed()
    {
        var junk = new byte[300];
        new Random(1).NextBytes(junk);
        File.WriteAllBytes(Path.Combine(_dir, "history.dat"), junk);

        Store().Load().ShouldBeEmpty();

        AssertSetAside();
    }

    [Fact]
    public void A_truncated_file_loads_as_empty_and_is_renamed()
    {
        Store().Save(Items());
        var path = Path.Combine(_dir, "history.dat");
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length / 2)]);

        Store().Load().ShouldBeEmpty();

        AssertSetAside();
    }

    [Fact]
    public void A_valid_blob_that_is_not_our_json_is_unreadable()
    {
        File.WriteAllBytes(Path.Combine(_dir, "history.dat"), DpapiInterop.Protect(Encoding.UTF8.GetBytes("not json at all")));

        Store().Load().ShouldBeEmpty();

        AssertSetAside();
    }

    [Fact]
    public void Two_unreadable_files_in_one_second_get_different_names()
    {
        var path = Path.Combine(_dir, "history.dat");
        File.WriteAllBytes(path, [1, 2, 3]);
        Store().Load();
        File.WriteAllBytes(path, [4, 5, 6]);
        Store().Load();
        Directory.GetFiles(_dir, "history.unreadable-*.dat").Length.ShouldBe(2);
    }

    [Fact]
    public void Saving_an_empty_list_removes_the_file()
    {
        var store = Store();
        store.Save(Items());
        store.Save([]);
        File.Exists(Path.Combine(_dir, "history.dat")).ShouldBeFalse();
    }

    [Fact]
    public void Delete_removes_the_file()
    {
        var store = Store();
        store.Save(Items());
        store.Delete();
        File.Exists(Path.Combine(_dir, "history.dat")).ShouldBeFalse();
    }

    [Fact]
    public void No_temp_file_is_left_after_a_save()
    {
        Store().Save(Items());
        Directory.GetFiles(_dir, "*.tmp").ShouldBeEmpty();
    }

    [Fact]
    public void A_file_that_cannot_be_read_now_is_never_overwritten()
    {
        var items = Items();
        Store().Save(items);
        var path = Path.Combine(_dir, "history.dat");
        var store = Store();

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            store.Load().ShouldBeEmpty();
            store.LastLoadStatus.ShouldBe(LoadStatus.NotReadNow);
            Should.Throw<IOException>(() => store.Save([items[0]]));
        }

        Store().Load().ShouldBe(items);
        store.Load().ShouldBe(items);
        store.LastLoadStatus.ShouldBe(LoadStatus.Loaded);
        Should.NotThrow(() => store.Save([items[0]]));
        Store().Load().Count.ShouldBe(1);
    }

    [Fact]
    public void Save_stays_refused_after_the_file_can_be_read_again_until_Load_is_called()
    {
        var items = Items();
        Store().Save(items);
        var info = new FileInfo(Path.Combine(_dir, "history.dat"));
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(me,
            System.Security.AccessControl.FileSystemRights.ReadData,
            System.Security.AccessControl.AccessControlType.Deny);
        var store = Store();
        var acl = info.GetAccessControl();
        acl.AddAccessRule(deny);
        info.SetAccessControl(acl);
        try
        {
            store.Load().ShouldBeEmpty();
        }
        finally
        {
            acl = info.GetAccessControl();
            acl.RemoveAccessRule(deny);
            info.SetAccessControl(acl);
        }

        store.LastLoadStatus.ShouldBe(LoadStatus.NotReadNow);
        store.NeedsLoad.ShouldBeTrue();

        // The lock is gone, but the caller has not received the items: nothing may be written over them.
        Should.Throw<IOException>(() => store.Save([items[1]]));
        Store().Load().ShouldBe(items);

        store.Load().ShouldBe(items);
        store.NeedsLoad.ShouldBeFalse();
        Should.NotThrow(() => store.Save([items[1]]));
        Store().Load().Count.ShouldBe(1);
    }

    [Fact]
    public void A_file_that_cannot_be_set_aside_is_left_and_not_overwritten()
    {
        var path = Path.Combine(_dir, "history.dat");
        byte[] junk = [9, 8, 7, 6, 5];
        File.WriteAllBytes(path, junk);
        var store = Store();

        // A reader that allows reading but not renaming: the read works, the move to the set-aside name fails.
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            store.Load().ShouldBeEmpty();
            store.LastLoadStatus.ShouldBe(LoadStatus.NotReadNow);
            store.NeedsLoad.ShouldBeTrue();
        }

        Should.Throw<IOException>(() => store.Save(Items()));
        File.ReadAllBytes(path).ShouldBe(junk);

        store.Load().ShouldBeEmpty();
        store.LastLoadStatus.ShouldBe(LoadStatus.SetAside);
        store.NeedsLoad.ShouldBeFalse();
        Should.NotThrow(() => store.Save(Items()));
    }

    [Fact]
    public void A_file_denied_by_the_ACL_is_not_read_now_and_not_overwritten()
    {
        var items = Items();
        Store().Save(items);
        var info = new FileInfo(Path.Combine(_dir, "history.dat"));
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        var deny = new System.Security.AccessControl.FileSystemAccessRule(me,
            System.Security.AccessControl.FileSystemRights.ReadData,
            System.Security.AccessControl.AccessControlType.Deny);
        var acl = info.GetAccessControl();
        acl.AddAccessRule(deny);
        info.SetAccessControl(acl);
        var store = Store();
        try
        {
            store.Load().ShouldBeEmpty();
            store.LastLoadStatus.ShouldBe(LoadStatus.NotReadNow);
            Should.Throw<IOException>(() => store.Save([items[0]]));
        }
        finally
        {
            acl = info.GetAccessControl();
            acl.RemoveAccessRule(deny);
            info.SetAccessControl(acl);
        }

        Store().Load().ShouldBe(items);
    }

    [Fact]
    public void Delete_removes_every_copy_in_the_folder()
    {
        var store = Store();
        store.Save(Items());
        File.WriteAllBytes(Path.Combine(_dir, "history.dat.tmp"), [1]);
        File.WriteAllBytes(Path.Combine(_dir, "history.unreadable-20260101-000000.dat"), [1]);
        File.WriteAllBytes(Path.Combine(_dir, "history.unreadable-20260101-000000-1.dat"), [1]);
        File.WriteAllBytes(Path.Combine(_dir, "other.txt"), [1]);

        store.Delete();

        Directory.GetFiles(_dir).Select(Path.GetFileName).ShouldBe(["other.txt"]);
    }

    [Fact]
    public void Delete_after_a_failed_read_lets_saving_start_again()
    {
        var store = Store();
        store.Save(Items());
        using (new FileStream(Path.Combine(_dir, "history.dat"), FileMode.Open, FileAccess.Read, FileShare.None))
            store.Load();
        store.Delete();
        Should.NotThrow(() => store.Save([Items()[0]]));
    }

    private void AssertSetAside()
    {
        File.Exists(Path.Combine(_dir, "history.dat")).ShouldBeFalse();
        var renamed = Directory.GetFiles(_dir, "history.unreadable-*.dat");
        renamed.Length.ShouldBe(1);
        _log.Lines.ShouldNotBeEmpty();
        _log.Lines.ShouldAllBe(l => !l.Contains("secret"));
        _log.Lines.ShouldContain(l => l.Contains(Path.GetFileName(renamed[0])));
    }

    private static bool Contains(byte[] hay, byte[] needle) => hay.AsSpan().IndexOf(needle) >= 0;
}
