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

    /// <summary>項目のないカテゴリも、名前と装飾ごと設定に残り、開き直しても編集できる。</summary>
    [Fact]
    public void EmptyCategorySurvivesSavingAndAcceptsItems()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModelWithCategory();
            viewModel.MarkSaved();

            viewModel.CreateCategory();
            Assert.True(viewModel.IsDirty);
            Assert.True(viewModel.IsCategoryEditable);
            viewModel.CategoryNameDraft = "あとで使う";
            viewModel.SelectedCategoryColor = "#4F8EF7";

            AppSettings saved = viewModel.ToSettings("", "", null);
            Assert.DoesNotContain(saved.RegularMenu, node => node.Id == saved.Categories[^1].Id);

            SettingsViewModel reopened = new(saved.Clone());
            MenuOutlineRow empty = reopened.MenuOutline.Single(row => row.Category == "あとで使う" && row.IsCategory);
            Assert.Equal(0, empty.ItemCount);
            Assert.Equal("#4F8EF7", empty.CategoryColor);
            Assert.Contains(reopened.KnownCategories, category => category.Name == "あとで使う");

            // 既存の項目をドラッグで入れる
            MenuOutlineRow moving = reopened.MenuOutline.Single(row => row.IsItem);
            Assert.Equal((true, "「あとで使う」の末尾へ移動"), reopened.DescribeMove(moving, empty, below: false));
            Assert.True(reopened.MoveOutlineRow(moving, empty, below: false));
            Assert.Equal(empty.CategoryId, reopened.Items[0].CategoryId);
            Assert.Equal(1, reopened.MenuOutline.Single(row => row.CategoryId == empty.CategoryId && row.IsCategory).ItemCount);

            // 明示的に削除したものは残らない
            reopened.SelectedOutlineRow = reopened.MenuOutline.Single(row => row.CategoryId == empty.CategoryId && row.IsCategory);
            reopened.RemoveSelectedCategory();
            Assert.DoesNotContain(reopened.ToSettings("", "", null).Categories, category => category.Name == "あとで使う");
        });
    }

    /// <summary>画面は最後の通知時点の値を表示し続けるため、通知の時点で値が正しいことを確かめる。</summary>
    [Fact]
    public void AddingItemWhileCategoryIsSelectedSwitchesEditor()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModelWithCategory();
            viewModel.SelectedOutlineRow = viewModel.MenuOutline.Single(row => row.IsCategory);
            bool categoryShown = viewModel.IsCategoryEditable;
            bool itemShown = viewModel.IsItemEditable;
            Assert.Equal((true, false), (categoryShown, itemShown));
            viewModel.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SettingsViewModel.IsCategoryEditable))
                {
                    categoryShown = viewModel.IsCategoryEditable;
                }
                else if (e.PropertyName == nameof(SettingsViewModel.IsItemEditable))
                {
                    itemShown = viewModel.IsItemEditable;
                }
            };

            ClipItem added = new() { Name = "新しい項目", Category = "仕事", CategoryId = "category-1" };
            viewModel.Items.Add(added);
            viewModel.SelectedItem = added;

            Assert.Equal((false, true), (categoryShown, itemShown));
        });
    }

    [Fact]
    public void CategoryNameFollowsTypingButNeverMergesByItself()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = CreateViewModelWithCategory();
            viewModel.CreateCategory();
            string createdId = viewModel.SelectedOutlineRow!.CategoryId;

            viewModel.CategoryNameDraft = "仕事";
            Assert.True(viewModel.CanMergeCategory);
            Assert.True(viewModel.HasCategoryNameProblem);
            Assert.Equal(2, viewModel.ToSettings("", "", null).Categories.Count);

            viewModel.CategoryNameDraft = "";
            Assert.False(viewModel.CanMergeCategory);
            Assert.True(viewModel.HasCategoryNameProblem);

            viewModel.CategoryNameDraft = "仕事2 ";
            Assert.False(viewModel.HasCategoryNameProblem);
            Assert.Equal("仕事2 ", viewModel.CategoryNameDraft);
            Assert.Equal(createdId, viewModel.SelectedOutlineRow!.CategoryId);
            Assert.Equal("仕事2", viewModel.SelectedOutlineRow.Category);

            viewModel.SelectedOutlineRow = viewModel.MenuOutline.Single(row => row.IsCategory && row.CategoryId == "category-1");
            viewModel.CategoryNameDraft = "業務";
            Assert.Equal("業務", viewModel.Items[0].Category);
            Assert.Equal("category-1", viewModel.Items[0].CategoryId);
        });
    }

    [Fact]
    public void DroppingAnItemIntoACategoryBelowDoesNotMoveTheCategory()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = new(new AppSettings
            {
                Items =
                [
                    new ClipItem { Id = "a", Name = "A" },
                    new ClipItem { Id = "b", Name = "B" },
                    new ClipItem { Id = "c", Name = "C", Category = "仕事" },
                    new ClipItem { Id = "d", Name = "D" },
                ],
            });
            MenuOutlineRow moving = viewModel.MenuOutline.Single(row => row.Item?.Id == "a");
            MenuOutlineRow category = viewModel.MenuOutline.Single(row => row.IsCategory);

            Assert.True(viewModel.MoveOutlineRow(moving, category, below: false));

            Assert.Equal(["b", "c", "a", "d"], viewModel.Items.Select(item => item.Id));
            Assert.Equal("仕事", viewModel.Items[2].Category);
        });
    }

    [Fact]
    public void MoveIsOfferedOnlyInDirectionsThatWork()
    {
        RunOnStaThread(() =>
        {
            SettingsViewModel viewModel = new(new AppSettings
            {
                Items =
                [
                    new ClipItem { Id = "a", Name = "A" },
                    new ClipItem { Id = "b", Name = "B" },
                    new ClipItem { Id = "c", Name = "C", ClipboardCondition = ClipboardMatchKind.Url },
                ],
            });
            Assert.Equal((false, true), (viewModel.CanMoveUp, viewModel.CanMoveDown));
            viewModel.MoveSelectedOutline(1);
            Assert.Equal((true, false), (viewModel.CanMoveUp, viewModel.CanMoveDown));
            Assert.True(viewModel.CanAddSeparator);

            // 条件付きの領域は別の並びで、区切り線は置けない
            viewModel.SelectedItem = viewModel.Items.Single(item => item.Id == "c");
            Assert.Equal((false, false), (viewModel.CanMoveUp, viewModel.CanMoveDown));
            Assert.False(viewModel.CanAddSeparator);
            (bool allowed, string hint) = viewModel.DescribeMove(
                viewModel.SelectedOutlineRow!, viewModel.MenuOutline.First(row => row.IsItem), below: false);
            Assert.False(allowed);
            Assert.Contains("表示する条件", hint);

            viewModel.SelectedItem = viewModel.Items.Single(item => item.Id == "a");
            viewModel.FilterText = "A";
            Assert.Equal((false, false), (viewModel.CanMoveUp, viewModel.CanMoveDown));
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
