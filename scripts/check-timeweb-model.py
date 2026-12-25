#!/usr/bin/env python3
"""One paid diagnostic request using Bots__Timeweb settings from .env. No retries."""

import argparse
import json
from pathlib import Path
import shlex
import sys
import time
import urllib.error
import urllib.request


class NoRedirects(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None  # Never forward the API key to a redirected endpoint.


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--env", type=Path, default=Path(__file__).resolve().parents[1] / ".env")
    parser.add_argument("--messages", type=Path, help="JSON array of messages for a diagnostic replay")
    parser.add_argument("--max-tokens", type=int, default=512, choices=range(1, 4097), metavar="1..4096")
    parser.add_argument("--thinking", choices=("enabled", "disabled"), help="Explicit DeepSeek thinking mode")
    args = parser.parse_args()
    names = {"Bots__Timeweb__ApiKey", "Bots__Timeweb__Model"}
    settings = {}
    try:
        for line in args.env.read_text(encoding="utf-8-sig").splitlines():
            name, separator, value = line.strip().removeprefix("export ").partition("=")
            if separator and name.strip() in names:
                parts = shlex.split(value, comments=True)
                if len(parts) > 1:
                    raise ValueError(f"Use quotes for {name.strip()} containing spaces.")
                settings[name.strip()] = parts[0] if parts else ""
    except (OSError, ValueError) as error:
        print(f"Cannot load .env ({type(error).__name__}). Check its path and quoting.", file=sys.stderr)
        return 1
    missing = sorted(name for name in names if not settings.get(name))
    if missing:
        print("Missing .env settings: " + ", ".join(missing), file=sys.stderr)
        return 1

    key = settings["Bots__Timeweb__ApiKey"]
    model = settings["Bots__Timeweb__Model"]

    def safe(value):
        return str(value).replace(key, "[REDACTED]")[:8000]

    payload = {
        "model": model,
        "stream": False,
        "max_tokens": args.max_tokens,
        "messages": [{"role": "user", "content": "Кто ты?"}],
    }
    if args.thinking:
        payload["thinking"] = {"type": args.thinking}
    if args.messages:
        try:
            messages = json.loads(args.messages.read_text(encoding="utf-8-sig"))
            if not isinstance(messages, list) or not messages or any(
                not isinstance(message, dict) or message.get("role") not in ("system", "user", "assistant")
                or not isinstance(message.get("content"), str) for message in messages
            ):
                raise ValueError("Invalid messages array.")
            payload["messages"] = messages
        except (OSError, ValueError):
            print("Cannot load messages JSON. No request sent.", file=sys.stderr)
            return 1
    request = urllib.request.Request(
        "https://api.timeweb.ai/v1/chat/completions",
        data=json.dumps(payload, ensure_ascii=False).encode("utf-8"),
        headers={"Authorization": f"Bearer {key}", "Content-Type": "application/json"},
        method="POST",
    )
    prompt_chars = sum(len(message["content"]) for message in payload["messages"])
    print(f"Model: {safe(model)}\nPrompt: {'custom messages' if args.messages else 'Кто ты?'} ({prompt_chars} chars)")
    print(f"max_tokens: {args.max_tokens}; timeout: 30s; requests: 1")
    if args.thinking:
        print(f"thinking: {args.thinking}")
    started = time.monotonic()
    try:
        with urllib.request.build_opener(NoRedirects()).open(request, timeout=30) as response:
            status = response.status
            body = response.read(65_537)
    except urllib.error.HTTPError as error:
        print(f"HTTP {error.code}; elapsed: {time.monotonic() - started:.2f}s")
        print(safe(error.read(8000).decode("utf-8", errors="replace")))
        return 1
    except (urllib.error.URLError, OSError, ValueError) as error:
        print(f"Request failed after {time.monotonic() - started:.2f}s ({type(error).__name__}): {safe(error)}")
        return 1

    elapsed = time.monotonic() - started
    print(f"HTTP {status}; elapsed: {elapsed:.2f}s")
    if elapsed > 5:
        print("Warning: exceeded the game server's 5-second HTTP timeout.")
    try:
        if len(body) > 65_536:
            raise ValueError("Response exceeded 64 KiB.")
        envelope = json.loads(body)
        choice = envelope["choices"][0]
        message = choice["message"]
        print(f"finish_reason: {safe(choice.get('finish_reason'))}")
        print(f"usage: {safe(json.dumps(envelope.get('usage'), ensure_ascii=False))}")
        content = message.get("content")
        print(f"content chars: {len(content) if isinstance(content, str) else 0}")
        if not isinstance(content, str) or not content.strip():
            print(f"No usable message.content; message fields: {safe(', '.join(message))}")
            print("A length finish_reason may mean reasoning exhausted the output token limit.")
            return 1
        print("Answer:\n" + safe(content))
        return 0
    except (ValueError, KeyError, IndexError, TypeError, AttributeError) as error:
        print(f"Unexpected response format ({type(error).__name__}).")
        return 1


if __name__ == "__main__":
    sys.exit(main())
