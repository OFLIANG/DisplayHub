using System.Text.Json;

namespace CodexBridge.Codex;

public sealed class RpcException : Exception
{
    public RpcException(int code, string message, JsonElement? data = null)
        : base(message)
    {
        Code = code;
        Data = data;
    }

    public int Code { get; }

    public new JsonElement? Data { get; }
}
