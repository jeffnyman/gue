# Browser host smoke test

How the browser page is checked without a person at the keyboard: publish it, serve it, and
drive headless Chrome over the DevTools protocol. Copied from Daventry's. Needs Node 22 or later
(for its built-in WebSocket) and Chrome.

```
dotnet publish src/Gue.Web -c Release -o <out>
node tools\BrowserSmoke\server.mjs <out>\wwwroot 8124
```

A publish compiles ahead of time, which takes about two minutes and needs the `wasm-tools`
workload; `-p:WasmAot=false` publishes interpreted, in seconds, when speed does not matter. Publish
into an empty folder: one published before keeps its old, fingerprinted runtime files beside the
new ones.

Python's http.server cuts off the runtime's larger files, which is why there is a server here.
Then drive the page, picking a game folder the way a person would:

```
set CHROME_PROFILE=F:\Apostle\GUE\artifacts\chrome-profile
node tools\BrowserSmoke\cdp.mjs "http://127.0.0.1:8124/" ^
    "wait:8000;files:#gue-folder|<Return to Zork's folder>;wait:60000;eval:document.querySelector('.controls button').click();wait:20000;shot:rtz.png"
```

The page's pickers are `#gue-folder` (a folder, read with its subfolders) and `#gue-story` (story
files and their Blorb). `?game=<manifest url>` makes the page load a game's files from the server
and start it by itself: the manifest is `{ "name": "...", "files": ["...", ...] }`, beside the
files.

The steps: `wait:<ms>`, `shot:<png>` of the page, `key:<Key>` (`Enter`, `Escape`, `F5`,
`ArrowRight`, a letter), `ctrl:<letter>` with Ctrl held (`ctrl:s`), `text:<chars>` typed one
by one, `click:<x>,<y>` in framebuffer pixels, `move:<x>,<y>` there without a click, `nav:` to
reload the page, `eval:<js>` to print a value, awaited when it is a promise
(`eval:document.querySelector('.status')?.textContent`, `eval:Object.keys(localStorage)`),
`title`, `files:<css selector>|<path>` to set a file input, and `downloads:<folder>` for where
the page's downloads go. Steps are separated by semicolons, so an `eval` cannot contain one: put a
longer script in a module beside the page and `import()` it. Confirmation dialogs are accepted
and echoed as `[dialog]`. The browser console, where the engines log and where the host prints
its ticks per second and milliseconds per tick every ten seconds, is echoed to the terminal.

Worth knowing:

- `CHROME_PROFILE` is where local storage and the kept games go (default: a folder in the temp
  directory). On the development machine, keeping a game in a profile under the temp directory
  fails for most files with "Failed to write blobs (IOError)", the antivirus holding the copies
  Chrome makes; a profile on another drive (`artifacts/` is ignored by Git) keeps every file.
- Headless Chrome only writes local storage to the profile when it exits cleanly, which the
  driver waits for; a killed browser loses the saves of that session.
- Headless Chrome plays the games' sound through the machine's speakers, so a run is audible; the
  page's `gueAudio` object (`eval:JSON.stringify(gueAudio)`) counts the chunks scheduled, the
  audible ones and the peak level without listening.
