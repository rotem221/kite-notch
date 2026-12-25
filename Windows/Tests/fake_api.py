"""Answers like the Anthropic and OpenAI APIs, on this PC only, so the whole way
from Kite through the real Claude Code and Codex can be checked without a key.
In one PowerShell window:

    py Windows/Tests/fake_api.py

and in another:

    $env:KITE_DATA = "$env:TEMP/kite-fake"; $env:KITE_FAKE_API = "http://127.0.0.1:8798"
    dotnet run --project Windows/Tests -- FakeAPI

With a file (a JSON list of texts) it plays Kite's brain in a whole task: the
first text is its first reply, and so on (tools/look.ps1 does this).
"""
import json
import sys
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer

KEYS = ("sk-ant-api03-made-up-for-tests-000000", "sk-proj-made-up-for-tests-000000")

LOG = []
REPLIES = json.load(open(sys.argv[1], encoding="utf-8")) if len(sys.argv) > 1 else None


class Handler(BaseHTTPRequestHandler):
    protocol_version = "HTTP/1.1"

    def reply(self, status, body, kind="application/json"):
        data = body.encode()
        self.send_response(status)
        self.send_header("Content-Type", kind)
        self.send_header("Content-Length", str(len(data)))
        if status == 401:
            self.send_header("x-should-retry", "false")  # as the real one does
        self.end_headers()
        self.wfile.write(data)

    def do_GET(self):
        if self.headers.get("Upgrade"):
            return self.reply(426, "{}")  # no web sockets here: plain requests
        if self.path == "/log":  # what was asked so far
            return self.reply(200, "\n".join(LOG), "text/plain")
        self.reply(200, json.dumps({"data": [], "models": []}))

    def do_POST(self):
        raw = self.rfile.read(int(self.headers.get("Content-Length") or 0))
        if self.headers.get("Content-Encoding"):
            return self.reply(415, "{}")
        body = json.loads(raw or "{}")
        key = self.headers.get("x-api-key") or (self.headers.get("Authorization") or "").removeprefix("Bearer ")
        if key not in KEYS and "wrong" not in key:
            LOG.append("ANOTHER SIGN-IN")  # (never what it was)
        if key not in KEYS:
            return self.reply(401, json.dumps({"type": "error", "error": {"type": "authentication_error", "message": "invalid x-api-key"}}))
        # What was asked, told back, so the test sees what really arrived.
        turns = body.get("messages") or body.get("input") or []
        said = [json.dumps(t, ensure_ascii=False) for t in turns if t.get("role") == "user"]
        pictures = sum(s.count('"image"') + s.count('"input_image"') for s in said)
        system = json.dumps([body.get("system"), body.get("instructions"), [t for t in turns if t.get("role") == "developer"]], ensure_ascii=False)
        # (Codex sends its tools among the messages.)
        given = (body.get("tools") or []) + [t for i in turns for t in i.get("tools") or []]
        tools = [t.get("name") or t.get("type") for t in given]
        if "web__run" in json.dumps(given):
            tools.append("web search")  # inside Codex's "exec"
        text = f"model={body.get('model')} turns={len(said)} pictures={pictures} system={'KITE-SYSTEM' in system} tools={tools}"
        if REPLIES is not None:
            done = sum(1 for t in turns if t.get("role") == "assistant")
            main = "How to act (text protocol)" in system
            LOG.append(f"{'TASK' if main else 'other'} reply {done} pictures {pictures}")
            text = (REPLIES[done] if done < len(REPLIES) else "Done.") if main else "-"
        if not body.get("stream"):  # Claude Code asks this way whether a model is there
            return self.reply(200, json.dumps({"id": "m0", "type": "message", "role": "assistant", "model": body.get("model"), "content": [{"type": "text", "text": text}],
                                               "stop_reason": "end_turn", "stop_sequence": None, "usage": {"input_tokens": 1, "output_tokens": 1}}))
        stream = self.messages if self.path.startswith("/v1/messages") else self.answers
        self.reply(200, "".join(f"event: {e['type']}\ndata: {json.dumps(e)}\n\n" for e in stream(body, text)), "text/event-stream")

    @staticmethod
    def messages(body, text):
        yield {"type": "message_start", "message": {"id": "m1", "type": "message", "role": "assistant", "model": body.get("model"), "content": [],
               "stop_reason": None, "stop_sequence": None, "usage": {"input_tokens": 10, "output_tokens": 1}}}
        yield {"type": "content_block_start", "index": 0, "content_block": {"type": "text", "text": ""}}
        yield {"type": "content_block_delta", "index": 0, "delta": {"type": "text_delta", "text": text}}
        yield {"type": "content_block_stop", "index": 0}
        yield {"type": "message_delta", "delta": {"stop_reason": "end_turn", "stop_sequence": None}, "usage": {"output_tokens": 9}}
        yield {"type": "message_stop"}

    @staticmethod
    def answers(body, text):
        item = {"type": "message", "id": "i1", "role": "assistant", "content": [{"type": "output_text", "text": text, "annotations": []}]}
        yield {"type": "response.created", "response": {"id": "r1"}}
        yield {"type": "response.output_item.added", "output_index": 0, "item": {**item, "content": []}}
        yield {"type": "response.output_text.delta", "item_id": "i1", "output_index": 0, "content_index": 0, "delta": text}
        yield {"type": "response.output_item.done", "output_index": 0, "item": item}
        yield {"type": "response.completed", "response": {"id": "r1", "usage": {"input_tokens": 10, "input_tokens_details": None, "output_tokens": 9,
               "output_tokens_details": None, "total_tokens": 19}}}

    def log_message(self, *a):
        LOG.append(f"{self.command} {self.path}")


ThreadingHTTPServer(("127.0.0.1", 8798), Handler).serve_forever()
