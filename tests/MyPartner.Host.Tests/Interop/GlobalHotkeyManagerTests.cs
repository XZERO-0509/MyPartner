using MyPartner.Host.Interop;
using Xunit;

namespace MyPartner.Host.Tests.Interop;

public sealed class GlobalHotkeyManagerTests
{
    [Theory]
    [InlineData("Ctrl+Alt+Space", Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT, 0x20u)]
    [InlineData("ctrl + alt + h", Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT, (uint)'H')]
    [InlineData("Win+Shift+F12", Win32Interop.MOD_WIN | Win32Interop.MOD_SHIFT, 0x7Bu)]
    [InlineData("Ctrl+Alt+/", Win32Interop.MOD_CONTROL | Win32Interop.MOD_ALT, 0xBFu)]
    [InlineData("Alt+Up", Win32Interop.MOD_ALT, 0x26u)]
    public void TryParseHotkey_ValidStrings_ReturnsExpectedModifiersAndVk(
        string input,
        uint expectedModifiers,
        uint expectedVk)
    {
        bool parsed = GlobalHotkeyManager.TryParseHotkey(input, out uint modifiers, out uint vk);

        Assert.True(parsed);
        Assert.Equal(expectedModifiers, modifiers);
        Assert.Equal(expectedVk, vk);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("Space")]
    [InlineData("Ctrl")]
    [InlineData("Ctrl+Alt")]
    [InlineData("Ctrl+Alt+UnknownKeyName")]
    [InlineData("Ctrl+Alt+A+B")]
    public void TryParseHotkey_InvalidStrings_ReturnsFalse(string input)
    {
        bool parsed = GlobalHotkeyManager.TryParseHotkey(input, out uint modifiers, out uint vk);

        Assert.False(parsed);
        Assert.Equal(0u, modifiers);
        Assert.Equal(0u, vk);
    }
}
