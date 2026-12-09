const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const yaml = require("js-yaml");
const { appendMissing, recentlyMerged } = require("./changelog");

function pull(number, body, merged = "2026-12-08T20:00:00Z") {
    return { number, body, user: { login: "Example" }, html_url: `https://github.com/example/game/pull/${number}`,
        merged_at: merged, updated_at: "2026-12-08T23:00:00Z" };
}

test("append merged notes once, preserving the old file and the author's changelog", t => {
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "pr-changelog-"));
    t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
    const file = path.join(dir, "Changelog.yml");
    const old = "Entries:\n- id: 50\n  url: https://github.com/example/game/pull/1\n";
    fs.writeFileSync(file, old);
    const batch = [
        pull(4, ":cl:\n- add: Four"),
        pull(1, ":cl:\n- add: Already published"),
        pull(2, "- fix: Outside the notes\n<!-- :cl: -->\n:cl: A Mapper\r\n- fix: A door opens.\r\n<!-- - add: Hidden -->"),
        pull(9, ":cl:\n- fix: Closed without merging", null),
        pull(3, ":cl:\n<!-- nothing to publish -->"),
        pull(6, null),
    ];
    assert.deepEqual(appendMissing(file, batch).map(e => e.id), [51, 52]);
    const first = fs.readFileSync(file, "utf8");
    assert.ok(first.startsWith(old));
    const entries = yaml.load(first).Entries;
    assert.equal(entries[1].author, "A Mapper");
    assert.deepEqual(entries[1].changes, [{ type: "Fix", message: "A door opens." }]);
    assert.equal(entries[2].author, "Example");
    assert.deepEqual(appendMissing(file, batch), []);
    assert.equal(fs.readFileSync(file, "utf8"), first);
});

test("page through closed PRs and select merges into main during the requested window", async () => {
    const recent = pull(150, ":cl:\n- add: A feature");
    const old = pull(1, "", "2026-10-01T00:00:00Z");
    const closed = pull(2, "", null);
    const pages = [Array(100).fill(closed), [old, recent]];
    const visited = [];
    const found = await recentlyMerged("example/game", Date.parse("2026-12-01"), async url => {
        assert.equal(url.searchParams.get("base"), "main");
        visited.push(url.searchParams.get("page"));
        return pages.shift();
    });
    assert.deepEqual(visited, ["1", "2"]);
    assert.deepEqual(found, [recent]);
});
