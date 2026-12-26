using System.Runtime.ExceptionServices;
using System.Threading;
using MyTaskTray.Models;
using MyTaskTray.ViewModels;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class SettingsViewModelDirtyTrackingTests
{
    [Fact]
    public void ChangingFormatMarksSettingsDirty()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.MarkSaved();

            viewModel.SelectedItem!.Format = ClipFormat.Markdown;

            Assert.True(viewModel.IsDirty);
        });
    }

    [Fact]
    public void ChangingApplyToEachLineMarksSettingsDirty()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel(ClipboardMatchKind.HasText);
            viewModel.MarkSaved();

            viewModel.SelectedItem!.ApplyToEachLine = true;

            Assert.True(viewModel.IsDirty);
        });
    }

    [Fact]
    public void AdoptingExternalSequenceValueDoesNotMarkSettingsDirty()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            viewModel.MarkSaved();

            viewModel.AdoptSequenceValue("item-1", 2);

            Assert.False(viewModel.IsDirty);
            Assert.Equal(2, viewModel.SelectedItem!.SequenceValue);
        });
    }

    [Fact]
    public void RetypingCategoryNameKeepsAppearanceOfSoleMemberCategory()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModelWithCategory();
            ClipItem item = viewModel.SelectedItem!;

            // 配置先の欄で 1 文字足して、元に戻す
            item.Category = "仕事あ";
            item.Category = "仕事";

            ClipCategory category = Assert.Single(viewModel.ToSettings("", "", null).Categories);
            Assert.Equal("category-1", category.Id);
            Assert.Equal("#4F8EF7", category.Color);
            Assert.Equal("category-1", item.CategoryId);
        });
    }

    [Fact]
    public void RecreatingExplicitlyRemovedCategoryStartsWithoutAppearance()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModelWithCategory();
            ClipItem item = viewModel.SelectedItem!;
            viewModel.SelectedOutlineRow = viewModel.MenuOutline.Single(row => row.IsCategory);

            viewModel.RemoveSelectedCategory();
            item.Category = "仕事";

            ClipCategory category = Assert.Single(viewModel.ToSettings("", "", null).Categories);
            Assert.NotEqual("category-1", category.Id);
            Assert.Empty(category.Color);
        });
    }

    /// <summary>折りたたんだままでも分かる要約が、設定を変えるたびに追従する。</summary>
    [Fact]
    public void SummariesDescribeTheSelectedItemAndFollowEdits()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModel();
            ClipItem item = viewModel.SelectedItem!;
            Assert.Equal("いつでも表示", viewModel.ConditionSummary);
            Assert.Equal("使わない", viewModel.ExpansionSummary);
            Assert.Equal("使わない", viewModel.VariablesSummary);

            HashSet<string?> changed = [];
            viewModel.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

            item.ClipboardCondition = ClipboardMatchKind.Url;
            item.ApplyToEachLine = true;
            item.AppProcess = "chrome.exe, msedge";
            item.AppTitlePattern = "/issues/";
            Assert.Equal(
                "Web URL のとき、各行に適用、chrome / msedge のみ、タイトルで絞り込み",
                viewModel.ConditionSummary);
            Assert.Contains(nameof(SettingsViewModel.ConditionSummary), changed);

            item.AppTitlePattern = "(";
            Assert.Contains("誤り", viewModel.ConditionSummary);

            item.ExpansionTrigger = ";sig";
            Assert.True(item.HasExpansionTrigger);
            Assert.Equal(";sig", viewModel.ExpansionSummary);

            item.UseVariables = true;
            item.UseForms = true;
            Assert.Equal("変数を展開、穴埋め式", viewModel.VariablesSummary);

            // 項目を移ると、その項目の要約に切り替わる
            viewModel.Items.Add(new ClipItem { Id = "item-2", Name = "別の項目" });
            changed.Clear();
            viewModel.SelectedItem = viewModel.Items[1];
            Assert.Equal("いつでも表示", viewModel.ConditionSummary);
            Assert.Contains(nameof(SettingsViewModel.VariablesSummary), changed);
        });
    }

    private static SettingsViewModel CreateViewModelWithCategory()
        => new(new AppSettings
        {
            Categories = [new ClipCategory { Id = "category-1", Name = "仕事", Color = "#4F8EF7" }],
            Items =
            [
                new ClipItem
                {
                    Id = "item-1",
                    Name = "項目",
                    Text = "本文",
                    Category = "仕事",
                    CategoryId = "category-1",
                },
            ],
        });

    private static SettingsViewModel CreateViewModel(
        ClipboardMatchKind clipboardCondition = ClipboardMatchKind.Always)
        => new(new AppSettings
        {
            Items =
            [
                new ClipItem
                {
                    Id = "item-1",
                    Name = "テスト項目",
                    Text = "テスト",
                    ClipboardCondition = clipboardCondition,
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
