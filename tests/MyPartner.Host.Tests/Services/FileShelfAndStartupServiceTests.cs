using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using Microsoft.Data.Sqlite;
using MyPartner.Core.Repositories;
using MyPartner.Core.Security;
using MyPartner.Core.Storage;
using MyPartner.Host.Services;
using Xunit;

namespace MyPartner.Host.Tests.Services;

public sealed class FileShelfAndStartupServiceTests : IAsyncLifetime
{
    private string _tempDir = string.Empty;
    private SqliteConnection _connection = null!;
    private ShelfClipboardRepository _repository = null!;

    public async Task InitializeAsync()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"mypartner-shelf-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _connection = await MyPartnerDatabase.InitializeAsync(Path.Combine(_tempDir, "test.db"));
        _repository = new ShelfClipboardRepository(_connection);
    }

    public async Task DisposeAsync()
    {
        SqliteConnection.ClearPool(_connection);
        await _connection.DisposeAsync();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    [Fact]
    public async Task FileShelfService_UsesIdOnlyLookupRoutesExecutablesToExplorerAndRemovesItems()
    {
        List<ProcessStartInfo> launched = [];
        var service = new FileShelfService(
            _repository,
            Dispatcher.CurrentDispatcher,
            getDialogOwner: () => null,
            getDragSource: () => null,
            startProcess: psi => launched.Add(psi));

        string txtPath = Path.Combine(_tempDir, "notes.txt");
        string ps1Path = Path.Combine(_tempDir, "script.ps1");
        await File.WriteAllTextAsync(txtPath, "hello");
        await File.WriteAllTextAsync(ps1Path, "Write-Host 'test'");

        FileShelfItem txtItem = await _repository.AddShelfItemAsync(txtPath);
        FileShelfItem ps1Item = await _repository.AddShelfItemAsync(ps1Path);

        // Safe non-executable opens directly via ShellExecute.
        FileOpenAction txtAction = await service.OpenFileByIdAsync(txtItem.Id);
        Assert.Equal(FileOpenAction.OpenDirect, txtAction);
        Assert.Single(launched);
        Assert.Equal(txtPath, launched[0].FileName);
        Assert.True(launched[0].UseShellExecute);

        // Executable script (.ps1) MUST route to explorer.exe /select,"..." instead of executing.
        launched.Clear();
        FileOpenAction ps1Action = await service.OpenFileByIdAsync(ps1Item.Id);
        Assert.Equal(FileOpenAction.RevealInExplorer, ps1Action);
        Assert.Single(launched);
        Assert.True(Path.IsPathFullyQualified(launched[0].FileName));
        Assert.Equal("explorer.exe", Path.GetFileName(launched[0].FileName), ignoreCase: true);
        Assert.Equal($"/select,\"{ps1Path}\"", launched[0].Arguments);
        Assert.False(launched[0].UseShellExecute);

        // Missing file on disk returns FileOpenAction.Missing cleanly without launching shell.
        File.Delete(txtPath);
        launched.Clear();
        Assert.Equal(FileOpenAction.Missing, await service.OpenFileByIdAsync(txtItem.Id));
        Assert.Empty(launched);

        // Unknown shelf ID returns null / KeyNotFoundException cleanly.
        await Assert.ThrowsAsync<KeyNotFoundException>(() => service.OpenFileByIdAsync(999_999));

        // RemoveItem removes SQLite record cleanly without deleting backing disk file.
        Assert.True(await service.RemoveItemAsync(ps1Item.Id));
        Assert.Null(await _repository.GetShelfItemByIdAsync(ps1Item.Id));
        Assert.True(File.Exists(ps1Path));
    }

    [Fact]
    public async Task StartupTaskService_FallsBackToRegistryInUnpackagedEnvironmentWithoutCrashing()
    {
        var startupService = new StartupTaskService();
        try
        {
            StartupToggleResult enableResult = await startupService.SetEnabledAsync(true);
            Assert.True(enableResult.Success);
            Assert.True(enableResult.Enabled);

            StartupTaskStatus status = await startupService.GetStatusAsync();
            Assert.True(status.IsAvailable);
            Assert.True(status.IsEnabled);
        }
        finally
        {
            // Always clean up so unit test runner (testhost.exe) is never left in HKCU Run.
            _ = await startupService.SetEnabledAsync(false);
        }
    }

    [Fact]
    public async Task HostSystemActions_SetStartupAsync_WiresThroughStartupTaskService()
    {
        var fakeBackend = new FakeStartupTaskBackend(StartupTaskOutcome.Disabled);
        var startupService = new StartupTaskService(fakeBackend);

        var actions = new HostSystemActions(
            Dispatcher.CurrentDispatcher,
            _ => { },
            () => { },
            () => { },
            () => Task.CompletedTask,
            () => null,
            startupTaskService: startupService);

        Assert.True(await actions.SetStartupAsync(true));
        Assert.Equal(StartupTaskOutcome.Enabled, fakeBackend.CurrentState);
        Assert.False(await actions.SetStartupAsync(false));
        Assert.Equal(StartupTaskOutcome.Disabled, fakeBackend.CurrentState);

        // Policy/user-disabled state throws friendly InvalidOperationException for HostCommandDispatcher error surfacing.
        fakeBackend.CurrentState = StartupTaskOutcome.DisabledByUser;
        InvalidOperationException ex = await Assert.ThrowsAsync<InvalidOperationException>(() => actions.SetStartupAsync(true));
        Assert.Contains("Startup", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class FakeStartupTaskBackend(StartupTaskOutcome initialState) : IStartupTaskBackend
    {
        public StartupTaskOutcome CurrentState { get; set; } = initialState;

        public Task<StartupTaskStatus> GetStatusAsync(string taskId, CancellationToken cancellationToken)
        {
            bool enabled = CurrentState is StartupTaskOutcome.Enabled or StartupTaskOutcome.EnabledByPolicy;
            return Task.FromResult(new StartupTaskStatus(true, enabled, CurrentState, null));
        }

        public Task<StartupToggleResult> SetEnabledAsync(string taskId, bool enabled, CancellationToken cancellationToken)
        {
            if (enabled)
            {
                if (CurrentState == StartupTaskOutcome.DisabledByUser)
                {
                    return Task.FromResult(new StartupToggleResult(
                        false,
                        false,
                        StartupTaskOutcome.DisabledByUser,
                        "Startup was disabled by the user in Windows Settings > Apps > Startup."));
                }

                CurrentState = StartupTaskOutcome.Enabled;
                return Task.FromResult(new StartupToggleResult(true, true, StartupTaskOutcome.Enabled, null));
            }

            CurrentState = StartupTaskOutcome.Disabled;
            return Task.FromResult(new StartupToggleResult(true, false, StartupTaskOutcome.Disabled, null));
        }
    }

    [Fact]
    public async Task RegistryStartupTaskBackend_TogglesAndCleansUpIsolatedRunKey()
    {
        string testSubKey = $@"Software\MyPartner.Tests.{Guid.NewGuid():N}";
        try
        {
            var backend = new StartupTaskService.RegistryStartupTaskBackend(
                subKeyPath: testSubKey,
                valueName: "MyPartnerTest",
                exePathProvider: () => @"C:\Apps\MyPartner\MyPartner.Host.exe");
            var service = new StartupTaskService(backend);

            StartupTaskStatus initial = await service.GetStatusAsync();
            Assert.True(initial.IsAvailable);
            Assert.False(initial.IsEnabled);

            StartupToggleResult enabled = await service.SetEnabledAsync(true);
            Assert.True(enabled.Success);
            Assert.True(enabled.Enabled);

            StartupTaskStatus afterEnable = await service.GetStatusAsync();
            Assert.True(afterEnable.IsEnabled);

            StartupToggleResult disabled = await service.SetEnabledAsync(false);
            Assert.True(disabled.Success);
            Assert.False(disabled.Enabled);

            StartupTaskStatus afterDisable = await service.GetStatusAsync();
            Assert.False(afterDisable.IsEnabled);
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(testSubKey, throwOnMissingSubKey: false);
        }
    }
}
