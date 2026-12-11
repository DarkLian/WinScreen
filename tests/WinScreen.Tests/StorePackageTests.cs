using Microsoft.Win32;
using WinScreen.Native;
using WinScreen.Pip;
using WinScreen.Tray;
using Xunit;

namespace WinScreen.Tests;

/// <summary>WinScreen from the Microsoft Store: what differs when it runs from an MSIX package.</summary>
public sealed class StorePackageTests : IDisposable
{
    private readonly string _key = @"Software\WinScreenTests\Store" + Guid.NewGuid().ToString("N");
    private readonly string _folder = Directory.CreateTempSubdirectory("winscreen-store-").FullName;

    public void Dispose()
    {
        Registry.CurrentUser.DeleteSubKeyTree(_key, throwOnMissingSubKey: false);
        Directory.Delete(_folder, recursive: true);
    }

    private sealed class FakeStore : IStoreStartup
    {
        public bool IsOn { get; private set; }
        public bool Blocked { get; init; }

        public void Set(bool on)
        {
            if (!Blocked) IsOn = on;
        }
    }

    private sealed class ForbiddenTasks : ITaskScheduler
    {
        public bool Exists(string name) => throw new InvalidOperationException("The sign-in task belongs to an installed copy.");
        public void Create(string name, string xml) => throw new InvalidOperationException();
        public void Delete(string name) => throw new InvalidOperationException();
    }

    [Fact]
    public void Only_a_packages_folder_makes_a_store_copy()
    {
        Assert.False(StorePackage.HoldsPackage(_folder));
        File.WriteAllText(Path.Combine(_folder, "AppxManifest.xml"), "");
        Assert.True(StorePackage.HoldsPackage(_folder));
    }

    /// <summary>The installed copy would follow it at its next start, and lose its own sign-in entry.</summary>
    [Fact]
    public void Its_startup_choice_is_not_saved_where_an_installed_copy_would_read_it()
    {
        var fromStore = new StartWithWindows(_key, NoTasks.Instance, store: new FakeStore());
        Assert.True(fromStore.ToSave(chosen: false, before: true));
        Assert.Null(fromStore.ToSave(chosen: true, before: null));
        var installed = new StartWithWindows(_key, NoTasks.Instance);
        Assert.False(installed.ToSave(chosen: false, before: true));
        Assert.Null(installed.ToSave(chosen: null, before: true));
    }

    /// <summary>Also when the tests are started by a packaged app, whose package they then carry.</summary>
    [Fact]
    public void The_tests_are_not_the_store_copy()
    {
        Assert.False(StorePackage.Installed);
        Assert.Null(StorePackage.Activation);
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WinScreen", "file.zip");
        Assert.Equal(file, StorePackage.OutsidePath(file));
    }

    [Fact]
    public void Starting_with_windows_is_the_packages_own_and_leaves_an_installed_copys_alone()
    {
        using (RegistryKey run = Registry.CurrentUser.CreateSubKey(_key)) run.SetValue("WinScreen", "\"C:\\Installed\\WinScreen.exe\"");
        var store = new FakeStore();
        var startup = new StartWithWindows(_key, new ForbiddenTasks(), () => false, store: store) { AsAdministrator = true };

        // The installed copy's entry, which a packaged program can read, doesn't say anything about this one.
        Assert.Null(startup.ReadValue());
        startup.IsOn = true;
        Assert.True(store.IsOn);
        Assert.True(startup.IsOn);
        object? before = startup.ReadValue();
        startup.IsOn = false;
        startup.RestoreValue(before);
        Assert.True(store.IsOn);
        startup.RestoreValue(null);
        Assert.False(store.IsOn);

        Assert.Equal("\"C:\\Installed\\WinScreen.exe\"", Registry.CurrentUser.OpenSubKey(_key)!.GetValue("WinScreen"));
        Assert.Null(startup.Copy);
    }

    /// <summary>
    /// Settings can be shared with an installed copy. Its saved choice, followed here too, would start both at sign-in;
    /// and Windows' own list of startup apps would be overruled every time WinScreen starts.
    /// </summary>
    [Fact]
    public void A_saved_choice_is_followed_only_outside_the_store()
    {
        var store = new FakeStore();
        new StartWithWindows(_key, NoTasks.Instance, store: store).Follow(true);
        Assert.False(store.IsOn);

        var installed = new StartWithWindows(_key, NoTasks.Instance);
        installed.Follow(null);
        Assert.False(installed.IsOn);
        installed.Follow(true);
        Assert.True(installed.IsOn);
        installed.Follow(false);
        Assert.False(installed.IsOn);
    }

    [Fact]
    public void A_choice_made_in_windows_settings_is_reported()
    {
        Assert.True(new StartWithWindows(_key, NoTasks.Instance, store: new FakeStore { Blocked = true }).Blocked);
        Assert.False(new StartWithWindows(_key, NoTasks.Instance, store: new FakeStore()).Blocked);
        Assert.False(new StartWithWindows(_key, NoTasks.Instance).Blocked);
    }

    [Fact]
    public void The_hover_helper_is_copied_out_once_and_again_when_it_changes()
    {
        string source = Path.Combine(_folder, "package", "WinScreen.Hover.dll"), state = Path.Combine(_folder, "state");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        File.WriteAllBytes(source, [1, 2, 3]);

        string first = HoverHelper.Place(source, state);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(first));
        DateTime written = File.GetLastWriteTimeUtc(first);
        Assert.Equal(first, HoverHelper.Place(source, state));
        Assert.Equal(written, File.GetLastWriteTimeUtc(first));

        // Changed by something else: the package's own contents again.
        File.WriteAllBytes(first, [9]);
        Assert.Equal(first, HoverHelper.Place(source, state));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(first));

        // A newer version while a program still holds the old one.
        File.WriteAllBytes(source, [4, 5, 6]);
        string second;
        using (new FileStream(first, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            second = HoverHelper.Place(source, state);
            Assert.NotEqual(first, second);
            Assert.Equal([4, 5, 6], File.ReadAllBytes(second));
            Assert.True(File.Exists(first));
        }
        Assert.Equal(second, HoverHelper.Place(source, state));
        Assert.Equal([second], Directory.GetFiles(state));
    }
}
