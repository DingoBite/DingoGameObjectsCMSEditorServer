# DingoGameObjectsCMSEditorServer

Runtime-capable, local authoring server for a mounted DingoCMS library. The
server edits `Application.persistentDataPath/assets` through staged `JObject`
changesets. The external module folders are the only authored content source:
the server does not use `AssetDatabase`, build Unity `.asset` files, or import
content back into the project. It never reloads the active gameplay catalog
after a commit.

## Assembly access

The Editor assembly grants internal access to DingoGameObjectsCMSEditorServer.Tests.Editor
so its existing tests can exercise the detached host's process lifecycle and launch arguments.

## Library and package contract

Each direct child of the mounted `assets` root is an independently versioned
module package. A package contains canonical asset JSON, physical resources,
and a derived `manifest.json`. Distribution or installation places the package
directly at `Application.persistentDataPath/assets/<module>`. In particular, a
clean game installation receives its required `base` package externally at
`Application.persistentDataPath/assets/base`; there is no Unity-project fallback
or editor export step.

New assets and modules are authored directly in this mounted library through
MCP. The current Web UI browses and edits existing assets; its future runtime
UI may expose the same generic create/clone operations. `manifest.json` is
always regenerated from the staged module state and cannot be edited as an
ordinary resource.

Directories directly under the assets root whose names begin with `.` are
operational directories, not DingoCMS modules. They are omitted from runtime
module discovery, EditorServer listings, and module counts. This allows the
assets root itself to contain a Git `.git` directory without exposing it as an
invalid module.

## Unity Editor window

Open `Dingo CMS/Editor Server` to manage the authoring server without
entering Play Mode or constructing a gameplay catalog. The MCP listener is a
standalone Python broker outside the Unity process. It does not build or launch
a Unity Player and never evaluates game scenes, player manifests or gameplay
build preprocessors. Compilation, domain reload, Play Mode and Unity restarts
therefore do not close or rebind the MCP port. Unity is only the launcher and
project-session client, matching the process boundary used by UnityMCP.
Project-specific authoring operations run in the connected Unity Editor, where
that project's CLR types and DingoCMS schemas are actually loaded.

All projects use the same loopback port and bearer token. `Start Server`
controls only the broker process owned by the current project, starts the
standalone broker, and connects the current project immediately. `Connect`
never launches a process: it only registers this project on a compatible shared
server that is already running, including one owned by another Unity project. `Disconnect`
removes only this project's route; it does not stop the shared process or
affect other projects. Python runtime, token, port and restart policy live under
the collapsed `Manual Server Launch` section.

Registration contains the project name, stable project id, project path, Unity
version and mounted `assets` root. The server returns an ephemeral `session_id`
and a readable instance id such as `ExampleProject@818a7e589799f061`.
The Unity Editor owns its authoring context and library lease and answers the
broker through one persistent authenticated WebSocket, using the same
register/registered/register_tools/execute/command_result lifecycle as
UnityMCP. Ping/pong renews the session lease, so crashed or closed Editors
disappear automatically. Sessions reconnect after a Unity domain reload while
the Editor session remains open.

MCP clients can read `dingocms://instances` to list the connected projects.
Every tool schema includes optional `dingo_cms_instance`. It may be omitted
when exactly one project is connected; with multiple projects it must contain
an instance id, project id, unique project name, or server-issued session id.
This is the same explicit multi-instance routing model used by UnityMCP.

The launcher records a project-scoped PID, process creation time, Python runtime
path, port, project id, broker-source fingerprint and random per-launch instance
token in `Library/DingoCmsEditorServer`. A host is reported as running only
after both the Windows executable identity and an authenticated `/health`
response match that record. Stop kills only that exact verified process. An
uncertain identity remains visibly retained and blocks a second daemon.
`Keep owned shared server running` restarts a confirmed crashed host with backoff;
the backoff and stable-health window survive domain reload. It does not bounce a
healthy host during compilation or reload.

Python 3 is required for the standalone broker. The launcher discovers
`python.exe` from `DINGO_CMS_BROKER_PYTHON`, `PATH`, common per-user installs or
`C:\\Python*`; it can also be selected under `Manual Server Launch`. The broker
fingerprint covers only the broker script and embedded Web editor. If either
changes while a broker is running, the window asks for a stop/start cycle. No
Unity build, build metadata sidecar or game-linked executable exists in this
flow. There is no in-Unity listener, command-line host, or alternative server
mode.

The `Configure` buttons are also explicit. Every project config points to the
same MCP URL. They update only this project's
`.codex/config.toml` and `.mcp.json`, preserve unrelated entries and store a
backup below `Library/DingoCmsEditorServer/ConfigBackups`. The reusable bearer
token is referenced through `DINGO_CMS_EDITOR_TOKEN`; it is never written into
either project config. The window does not modify the user's global Codex or
Claude Code configuration.

`DINGO_CMS_EDITOR_TOKEN` is the reusable MCP bearer token shared by the Unity
projects and clients. Unity exposes only a separate one-time Web bootstrap URL,
never the reusable bearer token.

The shared listener and Unity session bridge are loopback-only:

```text
MCP: http://127.0.0.1:17844/mcp
Web: http://127.0.0.1:17844/
Unity bridge: ws://127.0.0.1:17844/hub/plugin
```

## Codex

The Unity window writes this block to the project-local `.codex/config.toml`
only after `Configure` is clicked. For manual setup, use:

```toml
[mcp_servers.dingo_cms]
url = "http://127.0.0.1:17844/mcp"
bearer_token_env_var = "DINGO_CMS_EDITOR_TOKEN"
```

## Claude Code

The Unity window writes the following project-local `.mcp.json` entry only
after `Configure` is clicked. For manual setup, use:

```json
{
  "mcpServers": {
    "dingo-cms": {
      "type": "http",
      "url": "http://127.0.0.1:17844/mcp",
      "headers": {
        "Authorization": "Bearer ${DINGO_CMS_EDITOR_TOKEN}"
      }
    }
  }
}
```

Do not commit the token.

## Authoring workflow

To rewrite one document, `asset_save` is the whole flow: it stages, validates
and publishes in a single call, and discards its staging copy if any step
fails. Pass the `documentSha256` returned by `asset_get` and a save over a
document that changed underneath is rejected with `content_conflict` instead of
overwriting it. Saving a document identical to the one on disk is reported as
`changed: false` and does not publish a new module revision.

To upload one file of any type - a sprite, an audio clip, a lookup table - use
`resource_put`. It publishes through the same single-call transaction. Send the
bytes inline as `base64`, or pass `sourcePath` and the server reads that file
from the editor host itself and copies it into the module; the same `sourcePath`
is available on the `putResource` changeset operation. With `sourcePath` the
target `relativePath` may be omitted to keep the source file name at the module
root, or end with `/` to keep that name inside the given folder. `expectedSha256`
guards an overwrite the way `documentSha256` guards a document, with an empty
string requiring the file to be new, and re-uploading identical bytes is
reported as `changed: false`. `resource_list` shows the module's files with
their size and `sha256`; asset documents and the derived manifest are not listed
there.

For anything wider - creating, cloning, deleting, several files or assets at
once - drive the changeset directly:

1. Read `cms_status`, `schema_list` and `asset_search`.
2. Start a changeset with the module's current `contentHash`.
3. Apply generic asset/resource operations.
4. Inspect `changeset_preview`.
5. Run `changeset_validate`.
6. Commit explicitly, or abort.

## Native prefab authoring and JSON publication

### Inspector queries and commands

Use the `dingocms://instances` MCP resource to select the Editor by project
path. Pass its `id` as `dingo_cms_instance` on each call. The Unity bridge
publishes the inspection tools in `tools/list` while it is connected.

| Tool | Arguments | Result |
| --- | --- | --- |
| `inspect_native` | Empty object, prefab `guid`, or a `key` object with `Mod`, `Type`, `Key`, and `Version`. Add `placementId` for a saved placement in a scene or level prefab. | In Edit mode, reads the project's prepared content. The result includes the profile fingerprint, mounted module hashes, source and effective GAC, field decisions, and the effective materialized hash. |
| `inspect_runtime` | `operation` and `target` | Run `sessions`, select a row, then call `stores` with its `sessionId` and `lifeGeneration`. Pass the chosen Store address to `tree`, `history`, `lock`, or `replication`. For `object`, pass a tree row's full `address`. |
| `inspect_history` | `operation`, `target`, optional `reader` | `history.start` and `history.stop` control collection for the addressed Store. Give independent consumers different reader names. Stop releases that reader. Closing the Editor bridge or leaving Play mode releases its readers. |
| `inspect_action` | `operation` and `request` copied from the chosen object's `actions` | Requests a typed Model command. The response reports its admission or reason. Read the card again after publication to observe the committed state. |

For example, after choosing an Editor, send the following arguments to
`inspect_runtime` to list its live worlds.

```json
{"dingo_cms_instance":"<id from instances>","operation":"sessions","target":{}}
```

Preserve the full captured address when requesting a card. For paging a Store,
pass `offset`, `limit`, and the original `expectedPublication`. If the
publication changed, read the first page again. History supports `afterVersion`.
The returned revision is the Store's completed publication. Cached requests can
fail after retirement or reentry. Recover by explicitly selecting the new life.

In Unity, open **Dingo CMS → Runtime Hierarchy**. Select a session and
Store to browse its objects. Selecting a registered GameObject in the Hierarchy
follows its current binding. Its Inspector header also opens that binding.
Choose a role when one GameObject has several bindings. In the GRO card, choose
a placement to select its exact GameObject in the Hierarchy.

`modules_list` includes `assetContentHash` and `dependsOn` from the same scanned
module revision. Use `contentHash` to guard a transaction and `assetContentHash`
to pin another module in `dependency.json`; the two hashes serve different
purposes. Dependency metadata can be updated through a validated changeset
using `putResource`, preserving all other declared dependencies.

Native prefab definitions use `DingoGameObjectsCMS.AssetObjects.Authoring.GameAssetAuthoring`
and the CMS Inspector, converter discovery, generated prefab index and instance
overrides. Their prefab is the authored source; they do not publish a parallel
JSON document. The removed `GameAssetObjectAuthoring` auto-bake and Inspector
hooks must not be registered against the native workflow.

`Editor.Authoring.GameAssetObjectAuthoringPublisher` remains an independent
transactional JSON-module API. It supports create, bake and delete through the
authoring executor, preserves asset identity, and rejects stale document hashes.
It does not depend on a prefab component or install automatic asset-save hooks.

## Web editor

The Web UI is the single-document path and exposes no changeset controls.
Select an asset on the left, edit it on the right, then press `Ctrl+S` or
`Save`. `Reload` discards local edits and re-reads the document from disk, and
leaving a document with unsaved edits asks first.

The document is browsed as folders. Objects and arrays are folders, scalars are
files, and the address bar is the asset's JSON Pointer, so `Components › 1`
really is `/Components/1`. An array element is captioned with its authored
`$type` rather than its index, because that is the name an author looks for.

| Gesture | Effect |
| --- | --- |
| Double-click, `Enter` | Open a folder, or focus a file's value |
| `Backspace`, `Up` | Leave the folder |
| Arrow keys | Move the selection across the grid |
| `New` | Insert an entry of the chosen type; object properties open for renaming |
| `F2`, `Rename` | Rename a property in place, keeping its position in the file |
| `Duplicate` | Copy an entry directly after the original |
| `Delete` | Remove the selected entry |
| `Ctrl+Z` / `Ctrl+Y` | Undo and redo, in both views, without moving the user |
| `JSON` | Switch to the raw text of the same document, and back |

Deletes are not confirmed - undo covers them. Switching to folders from the raw
text requires the text to parse; an invalid document stays in text view.

Changesets are staged outside the mounted `assets` root. Commit rechecks the
live hash before a recoverable directory swap, so two clients cannot silently
overwrite each other. The server derives `manifest.json`; clients do not edit
it directly. One process owns an OS-level lease for the library; connect Codex,
Claude Code and the Web UI to that same daemon instead of starting competing
servers.

Authored fields remain canonical JSON documents. The server discovers allowed
root/component `$type` aliases, but deliberately does not create a second
reflection-driven field model.

Component arrays use wider cards in the folder view. A one-level child
component set is shown as a separate `Child N` card with its stable ordinal and
component chips. Collider-shape cards summarize only the fields relevant to
their selected shape. The client also surfaces local composition errors such as
a missing shape, combined solid and trigger roles, invalid dimensions, an empty
child set, duplicate child components, or recursive child composition. Child
cards report these errors without requiring the child to be opened first.
These hints do not replace server schema/materialization validation and do not
rewrite the canonical JSON.
