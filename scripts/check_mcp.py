"""Interoperability check using the official Python MCP SDK."""
import asyncio
import json
import os
from pathlib import Path
import subprocess
import tempfile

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
    with tempfile.TemporaryDirectory() as base:
        await check_workspace(str(binary), str(Path(base) / "workspace"))


async def check_workspace(binary, folder):
    """A draft made in one session is there in the next."""
    who = ["--as", "sdk-check", "--profile", "development"]
    enroll = [binary, "assistant", "--workspace", folder, "enroll", "sdk-check", "development"]
    subprocess.run(enroll, check=True, stdout=subprocess.DEVNULL)
    params = StdioServerParameters(command=binary, args=["mcp", "--workspace", folder, *who])

    async def call(client, name, args):
        result = await client.call_tool(name, args)
        return field(result, "isError", "is_error"), json.loads(result.content[0].text)

    async with stdio_client(params) as streams, ClientSession(*streams) as client:
        await client.initialize()
        names = {t.name for t in (await client.list_tools()).tools}
        assert {"help.read", "draft.update", "task.due"} <= names
        assert not {"draft.approve", "page.check"} & names
        failed, made = await call(client, "draft.create", {"text": "one\ntwo", "kind": "email"})
        assert not failed
    async with stdio_client(params) as streams, ClientSession(*streams) as client:
        await client.initialize()
        failed, kept = await call(client, "draft.read", {"id": made["id"]})
        assert not failed and kept["text"] == "one\ntwo"
        old = {"id": made["id"], "revision": 9, "text": "x"}
        failed, why = await call(client, "draft.update", old)
        assert failed and why["code"] == "changed"
    print("PASS workspace discovery, a draft kept between sessions, a refused old revision")


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Remove -O to enable assertions")
    asyncio.run(asyncio.wait_for(check(), 45))
