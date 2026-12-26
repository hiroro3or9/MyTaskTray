using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Input;
using MyTaskTray.Models;
using MyTaskTray.Services;
using MyTaskTray.ViewModels;
using Xunit;

namespace MyTaskTray.Tests;

/// <summary>
/// Swap コピーのうち、自動で確かめられる範囲を固定する。
///
/// <para>
/// 入れ替えそのもの（Ctrl+C / Ctrl+V の送信、貼り付け先の反応、待ち時間）は
/// 実機でしか確かめられない。ここで押さえるのは設定の解釈と往復だけ。
/// 実機で確認する項目は DESIGN_SWAP_COPY.md §9 を参照。
/// </para>
/// </summary>
public sealed class SwapCopySettingsTests
{
    [Fact]
    public void SwapCopyHotKeyIsNormalizedForSaving()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.SwapCopyHotKey = "ctrl+alt+s";

            Assert.False(viewModel.HasHotKeyErrors);
            viewModel.NormalizeHotKeys();
            Assert.Equal("Ctrl+Alt+S", viewModel.SwapCopyHotKey);
        });
    }

    [Fact]
    public void EmptySwapCopyHotKeyMeansDisabled()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.SwapCopyHotKey = "   ";

            Assert.False(viewModel.HasHotKeyErrors);
            viewModel.NormalizeHotKeys();
            Assert.Empty(viewModel.SwapCopyHotKey);
        });
    }

    /// <summary>
    /// 修飾キーのないキーは、そのキーが全アプリで打てなくなるため受け付けない。
    /// メニュー用のホットキーと同じ判定を共用していることの確認でもある。
    /// </summary>
    [Fact]
    public void SwapCopyHotKeyWithoutModifierIsRejected()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.SwapCopyHotKey = "S";

            Assert.True(viewModel.HasHotKeyErrors);
            Assert.Equal("Swap コピー", Assert.Single(viewModel.HotKeys, row => row.HasError).Label);
        });
    }

    /// <summary>重複はどちらを直してもよいため両方の行に出し、片方を直すと両方から消える。</summary>
    [Fact]
    public void DuplicateHotKeysAreReportedOnBothRowsUntilOneIsFixed()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            HotKeyRow palette = viewModel.HotKeys.Single(row => row.Label == "検索パレット");
            HotKeyRow split = viewModel.HotKeys.Single(row => row.Label == "分割して貼り付け");

            palette.Value = "Ctrl+Alt+P";
            split.Value = "alt+ctrl+p";

            Assert.Contains("分割して貼り付け", palette.Error);
            Assert.Contains("検索パレット", split.Error);
            Assert.True(viewModel.HasHotKeyErrors);

            palette.Value = string.Empty;

            Assert.False(palette.HasError || split.HasError || viewModel.HasHotKeyErrors);
            Assert.Equal("alt+ctrl+p", viewModel.SplitHotKey);
        });
    }

    /// <summary>登録するキーを増やしたとき、設定欄や登録側の追加漏れ・取り違えに気づけるようにする。</summary>
    [Fact]
    public void EveryRegisteredHotKeyHasItsOwnRow()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            for (int i = 0; i < viewModel.HotKeys.Count; i++)
            {
                viewModel.HotKeys[i].Value = "Ctrl+Alt+F" + (i + 1);
            }

            AppSettings saved = viewModel.ToSettings(viewModel.MenuHotKey, viewModel.SwapCopyHotKey, null);
            Assert.Equal(
                viewModel.HotKeys.Select(row => (row.Label, row.Value)).Order(),
                WorkflowKeys.Bindings(saved).Select(binding => (binding.Label, binding.Key)).Order());
        });
    }

    [Theory]
    [InlineData(Key.V, ModifierKeys.Control | ModifierKeys.Alt, "Ctrl+Alt+V")]
    [InlineData(Key.S, ModifierKeys.Control | ModifierKeys.Alt, "Ctrl+Alt+S")]
    [InlineData(Key.D7, ModifierKeys.Alt | ModifierKeys.Shift, "Alt+Shift+7")]
    [InlineData(Key.F5, ModifierKeys.Control, "Ctrl+F5")]
    [InlineData(Key.F13, ModifierKeys.None, "F13")]
    [InlineData(Key.ImeNonConvert, ModifierKeys.None, "無変換")]
    [InlineData(Key.Apps, ModifierKeys.None, "アプリケーション")]
    public void PressedKeysBecomeHotKeys(Key key, ModifierKeys modifiers, string expected)
    {
        Assert.True(AppSettingsView.TryGetGesture(key, modifiers, out HotKeyGesture gesture));
        Assert.Equal(expected, gesture.DisplayName);
    }

    /// <summary>欄の編集・保存・ウィンドウを閉じる操作と、ふつうの文字入力は奪わない。</summary>
    [Theory]
    [InlineData(Key.V, ModifierKeys.Control)]
    [InlineData(Key.A, ModifierKeys.Control)]
    [InlineData(Key.S, ModifierKeys.Control)]
    [InlineData(Key.F4, ModifierKeys.Alt)]
    [InlineData(Key.C, ModifierKeys.None)]
    [InlineData(Key.C, ModifierKeys.Shift)]
    [InlineData(Key.Tab, ModifierKeys.None)]
    [InlineData(Key.LeftCtrl, ModifierKeys.Control)]
    public void EditingKeysStayInTheTextBox(Key key, ModifierKeys modifiers)
        => Assert.False(AppSettingsView.TryGetGesture(key, modifiers, out _));

    [Fact]
    public void WorkflowSettingsTrackEditsAndSurviveSaving()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel vm = CreateViewModel();
            vm.MarkSaved();
            vm.MemoryHotKey = "Ctrl+Alt+M";
            Assert.True(vm.IsDirty);
            vm.FixedVariables["部署"] = "営業";
            vm.MarkSaved();
            vm.PaletteHotKey = "Ctrl+Alt+P";
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.ShowPalette = false;
            vm.PaletteCenter = vm.PaletteCopyOnEnter = true;
            vm.RestorePaletteClipboard = false;
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.SequentialHotKey = "Ctrl+Alt+C";
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.SplitHotKey = "Ctrl+Alt+S";
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.JoinHotKey = "Ctrl+Alt+J";
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.RestoreSplitClipboard = false;
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.SelectionHotKey = "Ctrl+Alt+T";
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.RestoreSelectionClipboard = false;
            Assert.True(vm.IsDirty);
            vm.MarkSaved();
            vm.SelectionRules = [new("user-1", "既定の置換", true, "abc", "def")];
            Assert.True(vm.IsDirty);
            var saved = vm.ToSettings("", "", null);
            Assert.Equal(vm.MemoryHotKey, saved.MemoryHotKey);
            Assert.Equal("営業", saved.FixedVariables["部署"]);
            Assert.Equal(vm.PaletteHotKey, saved.PaletteHotKey);
            Assert.True(saved.PaletteCenter && saved.PaletteCopyOnEnter);
            Assert.False(saved.ShowPalette || saved.RestorePaletteClipboard);
            Assert.Equal(vm.SequentialHotKey, saved.SequentialHotKey);
            Assert.Equal(vm.SequentialHotKey, saved.Clone().SequentialHotKey);
            Assert.Equal(vm.SplitHotKey, saved.SplitHotKey);
            Assert.Equal(vm.JoinHotKey, saved.JoinHotKey);
            Assert.False(saved.RestoreSplitClipboard);
            Assert.False(saved.RestoreSelectionClipboard);
            Assert.Equal(vm.SelectionHotKey, saved.SelectionHotKey);
            Assert.Equal(vm.SelectionRules, saved.SelectionRules);
            Assert.NotSame(vm.SelectionRules, saved.SelectionRules);
        });
    }

    [Fact]
    public void ChangingSwapCopyHotKeyMarksSettingsDirty()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.MarkSaved();

            viewModel.SwapCopyHotKey = "Ctrl+Alt+S";

            Assert.True(viewModel.IsDirty);
        });
    }

    [Fact]
    public void SwapCopyHotKeySurvivesTheSettingsRoundTrip()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel(swapCopyHotKey: "Ctrl+Alt+S");

            Assert.Equal("Ctrl+Alt+S", viewModel.SwapCopyHotKey);

            AppSettings saved = viewModel.ToSettings(
                normalizedMenuHotKey: "Ctrl+Alt+V",
                normalizedSwapCopyHotKey: "Ctrl+Alt+S",
                validatedSprint: null);

            Assert.Equal("Ctrl+Alt+S", saved.SwapCopyHotKey);
            Assert.Equal("Ctrl+Alt+S", saved.Clone().SwapCopyHotKey);
        });
    }

    /// <summary>設定を持たない古い設定ファイルでは、Swap コピーは無効のままになる。</summary>
    [Fact]
    public void SwapCopyIsDisabledByDefault()
        => Assert.Empty(new AppSettings().SwapCopyHotKey);

    [Fact]
    public void EmptySnapshotHasNothingToRestore()
    {
        Assert.True(ClipboardSnapshot.Empty.IsEmpty);
        Assert.Equal(0, ClipboardSnapshot.Empty.FormatCount);
        Assert.Empty(ClipboardSnapshot.Empty.Text);
    }

    /// <summary>
    /// 控えは形式ごとに持ち、代表の文字列とは別に数える。
    /// 文字列を持たない内容（画像だけなど）でも「空」にはならない。
    /// </summary>
    [Fact]
    public void SnapshotKeepsEveryFormatBesideItsText()
    {
        ClipboardSnapshot snapshot = new(
            [
                new ClipboardSnapshot.Entry("UnicodeText", "あいう"),
                new ClipboardSnapshot.Entry("HTML Format", "<p>あいう</p>"),
            ],
            "あいう");

        Assert.False(snapshot.IsEmpty);
        Assert.Equal(2, snapshot.FormatCount);
        Assert.Equal("あいう", snapshot.Text);
    }

    [Fact]
    public void SnapshotWithoutTextIsStillRestorable()
    {
        ClipboardSnapshot snapshot = new(
            [new ClipboardSnapshot.Entry("Bitmap", new object())],
            string.Empty);

        Assert.False(snapshot.IsEmpty);
        Assert.Empty(snapshot.Text);
    }

    private static SettingsViewModel CreateViewModel(string swapCopyHotKey = "")
        => new(new AppSettings
        {
            SwapCopyHotKey = swapCopyHotKey,
            Items =
            [
                new ClipItem
                {
                    Id = "item-1",
                    Name = "テスト項目",
                    Text = "テスト",
                },
            ],
        });

    private static void RunOnStaThread(Action action)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        Assert.True(thread.Join(TimeSpan.FromSeconds(10)), "STA テストが時間内に完了しませんでした。");
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
