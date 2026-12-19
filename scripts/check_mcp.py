"""Interoperability check using the official Python MCP SDK."""
import asyncio
import json
import os
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


def field(obj, camel, snake):
    """mcp 1.x uses camelCase attributes, 2.x uses snake_case. Accept both, and fail if neither."""
    for name in (camel, snake):
        if hasattr(obj, name):
            return getattr(obj, name)
    raise AssertionError(f"{type(obj).__name__} has neither {camel} nor {snake}")


async def check():
    binary = Path(__file__).resolve().parents[1] / "target" / "release" / (
        "ridge.exe" if os.name == "nt" else "ridge"
    )
    params = StdioServerParameters(command=str(binary), args=["mcp"])
    async with stdio_client(params) as streams, ClientSession(*streams) as client:
        handshake = await client.initialize()
        assert field(handshake, "protocolVersion", "protocol_version") == "2025-11-25"
        tools = await client.list_tools()
        assert {t.name for t in tools.tools} == {
            "draft.create", "draft.cancel", "draft.list", "guide.read"
        }
        guide = await client.call_tool("guide.read", {})
        assert guide.content[0].text == "Ridge fixture guide"
        for _ in range(32):
            draft = await client.call_tool("draft.create", {"text": "test"})
            assert not field(draft, "isError", "is_error")
        blocked = await client.call_tool("draft.create", {"text": "extra"})
        assert field(blocked, "isError", "is_error")
        pending = await client.call_tool("draft.list", {})
        labels = json.loads(pending.content[0].text)
        assert len(set(labels)) == 32
        result = await client.call_tool("draft.cancel", {"id": labels[0]})
        assert not field(result, "isError", "is_error")
        retry = await client.call_tool("draft.create", {"text": "retry"})
        assert not field(retry, "isError", "is_error")
    print("PASS MCP initialize, discovery, guide, capacity, cancellation, retry and shutdown")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Remove -O to enable assertions")
    asyncio.run(asyncio.wait_for(check(), 30))
