# Client configuration and `config.json`

## Client blocks

None of these files live in the CorelDRAW repository — each is the client's own configuration.

### Any Streamable-HTTP client

```json
{
  "mcpServers": {
    "coreldraw": { "url": "http://127.0.0.1:8765/mcp" }
  }
}
```

### Claude Desktop (stdio bridge, needs Node.js)

`claude_desktop_config.json`:

```json
{
  "mcpServers": {
    "coreldraw": {
      "command": "npx",
      "args": ["-y", "mcp-remote", "http://127.0.0.1:8765/mcp"]
    }
  }
}
```

### Cursor

`~/.cursor/mcp.json`:

```json
{
  "mcpServers": {
    "coreldraw": { "url": "http://127.0.0.1:8765/mcp" }
  }
}
```

### MiMoCode

`.mimocode/mimocode.json` (project) or `~/.config/mimocode/mimocode.jsonc` (global):

```json
{
  "mcp": {
    "coreldraw": {
      "type": "remote",
      "url": "http://127.0.0.1:8765/mcp"
    }
  }
}
```

### OpenCode

`opencode.json`:

```json
{
  "mcp": {
    "coreldraw": {
      "type": "remote",
      "url": "http://127.0.0.1:8765/mcp",
      "enabled": true
    }
  }
}
```

## Manual verification without a client

```powershell
$url = 'http://127.0.0.1:8765/mcp'

# 1. initialize
Invoke-RestMethod $url -Method Post -ContentType 'application/json' -Body '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","clientInfo":{"name":"manual"}}}'

# 2. list tools
Invoke-RestMethod $url -Method Post -ContentType 'application/json' -Body '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'

# 3. call one
Invoke-RestMethod $url -Method Post -ContentType 'application/json' -Body '{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_document_info","arguments":{}}}'
```

`GET http://127.0.0.1:8765/health` returns `ok`.

## `config.json`

`config.json` sits next to `CorelMcp.CorelAddon`. Every field, its type, default, effect and when it takes
effect are in `config-fields.md` — the single owner of that table.

`server_status` → `logPath` names the log file in use, primary or fallback; `server_log` returns the
last lines (up to 500) over MCP.

## Where the files live on disk

`<CorelDRAW>\Programs64\Addons\CorelMcp\` holds `CorelMcp.CorelAddon`, the zero-byte `Coreldrw.addon`
marker, `AppUI.xslt`, `UserUI.xslt` and `config.json`. There is no per-user add-on location:
`%APPDATA%`, `%LOCALAPPDATA%` and `%ProgramData%` are not scanned by CorelDRAW, and installing
requires administrator rights.
