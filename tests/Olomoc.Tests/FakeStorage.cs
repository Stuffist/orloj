using Microsoft.JSInterop;

namespace Olomoc.Tests;

/// <summary>In-memory localStorage: one instance = one device.</summary>
internal sealed class FakeStorage : IJSRuntime
{
    private readonly Dictionary<string, string> _items = new();

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        var key = (string)args![0]!;
        object? result = null;
        switch (identifier)
        {
            case "localStorage.getItem": result = _items.GetValueOrDefault(key); break;
            case "localStorage.setItem": _items[key] = (string)args[1]!; break;
            case "localStorage.removeItem": _items.Remove(key); break;
            default: throw new NotSupportedException(identifier);
        }
        return ValueTask.FromResult((TValue)result!);
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}
