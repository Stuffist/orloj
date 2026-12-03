using Microsoft.JSInterop;

namespace Olomoc.Services;

public static class Clipboard
{
    /// <summary>Copies the text; false if the clipboard is unavailable (insecure context, refusal): the text stays shown, selectable.</summary>
    public static async Task<bool> CopyAsync(this IJSRuntime js, string text)
    {
        try
        {
            await js.InvokeVoidAsync("navigator.clipboard.writeText", text);
            return true;
        }
        catch (JSException) { return false; }
    }
}
