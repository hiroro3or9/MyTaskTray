using MyTaskTray.Services;
using Xunit;

namespace MyTaskTray.Tests;

public sealed class ClipboardTextActionsTests
{
    [Theory]
    [InlineData("", 0)]
    [InlineData(" 日本語 ABC ", 9)]
    [InlineData(" \t　", 3)]
    [InlineData("あ\r\nい\n", 4)]
    [InlineData("か\u3099", 1)]
    [InlineData("𠮷😀👩‍💻🇯🇵", 4)]
    public void CountsTextElementsIncludingWhitespace(string text, int expected)
    {
        Assert.Equal(expected, ClipboardTextActions.CountCharacters(text));
    }
}
