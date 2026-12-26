import fs from "node:fs";
import path from "node:path";

/**
 * HTTP client for the FlaxMCP editor plugin bridge.
 *
 * Port resolution order:
 *   1. FLAX_MCP_PORT env var (explicit)
 *   2. <FLAX_PROJECT>/Cache/flax-mcp.json port file written by the plugin
 *   3. last successful port
 *   4. default 8765 (with automatic scan of 8765..8774 on connection failure)
 */
export class FlaxClient {
  private readonly envPort: number | null;
  private readonly projectDir: string | null;
  private readonly token: string | null;
  private lastPort: number | null = null;

  static readonly DEFAULT_PORT = 8765;

  constructor() {
    const envPort = process.env.FLAX_MCP_PORT;
    this.envPort = envPort && /^\d+$/.test(envPort) ? parseInt(envPort, 10) : null;
    this.projectDir = process.env.FLAX_PROJECT ?? null;
    this.token = process.env.FLAX_MCP_TOKEN ?? null;
  }

  private portFromFile(): number | null {
    if (!this.projectDir) return null;
    try {
      const file = path.join(this.projectDir, "Cache", "flax-mcp.json");
      const data = JSON.parse(fs.readFileSync(file, "utf8"));
      if (typeof data.port === "number" && data.port > 0) return data.port;
    } catch {
      // Port file absent or unreadable.
    }
    return null;
  }

  private resolvePort(): number {
    return this.envPort ?? this.portFromFile() ?? this.lastPort ?? FlaxClient.DEFAULT_PORT;
  }

  private headers(): Record<string, string> {
    const h: Record<string, string> = { "Content-Type": "application/json" };
    if (this.token) h["X-MCP-Token"] = this.token;
    return h;
  }

  private baseUrl(port: number): string {
    return `http://127.0.0.1:${port}`;
  }

  private friendlyError(err: unknown, port: number): Error {
    const msg = err instanceof Error ? err.message : String(err);
    if (/fetch failed|ECONNREFUSED|ECONNRESET|ENOTFOUND|abort/i.test(msg)) {
      return new Error(
        `Cannot reach the Flax Editor bridge at ${this.baseUrl(port)}. ` +
          `Make sure Flax Editor is open on a project with the FlaxMCP plugin installed and loaded ` +
          `(see flax-mcp/README.md). Original error: ${msg}`,
      );
    }
    return err instanceof Error ? err : new Error(msg);
  }

  /** Pings the editor bridge. */
  async ping(): Promise<unknown> {
    const port = this.resolvePort();
    try {
      const res = await fetch(`${this.baseUrl(port)}/ping`, {
        headers: this.headers(),
        signal: AbortSignal.timeout(5000),
      });
      const json = (await res.json()) as { ok: boolean; result?: unknown; error?: string };
      if (!json.ok) throw new Error(json.error ?? "ping failed");
      this.lastPort = port;
      return json.result;
    } catch (err) {
      throw this.friendlyError(err, port);
    }
  }

  /** Executes a bridge command on the editor main thread. */
  async command(command: string, params: Record<string, unknown> = {}, timeoutMs = 30000): Promise<unknown> {
    let port = this.resolvePort();
    try {
      return await this.doCommand(port, command, params, timeoutMs);
    } catch (err) {
      // If the port was guessed, scan the default range once (plugin may have shifted ports).
      if (this.envPort == null && this.isConnectionError(err)) {
        for (let p = FlaxClient.DEFAULT_PORT; p < FlaxClient.DEFAULT_PORT + 10; p++) {
          if (p === port) continue;
          try {
            const result = await this.doCommand(p, command, params, timeoutMs);
            this.lastPort = p;
            return result;
          } catch {
            // keep scanning
          }
        }
      }
      throw this.friendlyError(err, port);
    }
  }

  private isConnectionError(err: unknown): boolean {
    const msg = err instanceof Error ? err.message : String(err);
    return /fetch failed|ECONNREFUSED|ECONNRESET/i.test(msg);
  }

  private async doCommand(port: number, command: string, params: Record<string, unknown>, timeoutMs: number): Promise<unknown> {
    const res = await fetch(`${this.baseUrl(port)}/command`, {
      method: "POST",
      headers: this.headers(),
      body: JSON.stringify({ command, params }),
      signal: AbortSignal.timeout(timeoutMs),
    });
    const json = (await res.json()) as { ok: boolean; result?: unknown; error?: string; stack?: string };
    if (!json.ok) {
      const stack = json.stack ? `\n${json.stack.split("\n").slice(0, 6).join("\n")}` : "";
      throw new Error((json.error ?? `Command '${command}' failed`) + stack);
    }
    this.lastPort = port;
    return json.result;
  }
}