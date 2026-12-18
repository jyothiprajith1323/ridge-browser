"""Interoperability check using the official Python MCP SDK."""
import asyncio
import json
import os
from pathlib import Path

from mcp import ClientSession, StdioServerParameters
from mcp.client.stdio import stdio_client


async def check():
    binary = Path(__file__).resolve().parents[1] / "target" / "release" / (
        "ridge.exe" if os.name == "nt" else "ridge"
    )
    params = StdioServerParameters(command=str(binary), args=["mcp"])
    async with stdio_client(params) as streams, ClientSession(*streams) as client:
        handshake = await client.initialize()
        assert handshake.protocolVersion == "2025-11-25"
        tools = await client.list_tools()
        assert {t.name for t in tools.tools} == {
            "draft.create", "draft.cancel", "draft.list", "guide.read"
        }
        guide = await client.call_tool("guide.read", {})
        assert guide.content[0].text == "Ridge fixture guide"
        for _ in range(32):
            draft = await client.call_tool("draft.create", {"text": "test"})
            assert not draft.isError
        blocked = await client.call_tool("draft.create", {"text": "extra"})
        assert blocked.isError
        pending = await client.call_tool("draft.list", {})
        labels = json.loads(pending.content[0].text)
        assert len(set(labels)) == 32
        result = await client.call_tool("draft.cancel", {"id": labels[0]})
        assert not result.isError
        retry = await client.call_tool("draft.create", {"text": "retry"})
        assert not retry.isError
    print("PASS MCP initialize, discovery, guide, capacity, cancellation, retry and shutdown")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Remove -O to enable assertions")
    asyncio.run(asyncio.wait_for(check(), 30))
