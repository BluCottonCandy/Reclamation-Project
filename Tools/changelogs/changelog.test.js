const { test } = require("node:test");
const assert = require("node:assert/strict");
const fs = require("node:fs");
const os = require("node:os");
const path = require("node:path");
const yaml = require("js-yaml");
const { appendMissing, recentlyMerged, pullsInBuild } = require("./changelog");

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

test("package the selected revision immediately, including multiple PRs before the bot commit", async t => {
    const repo = "example/game";
    const api = "https://api.github.com/repos/example/game";
    const merged = (number, sha) => ({
        ...pull(number, `:cl:\n- fix: Change ${number}`), base: { ref: "main" }, merge_commit_sha: sha,
    });
    const first = merged(10, "merge");
    const newest = merged(11, "squash");
    const custom = merged(12, "custom");
    const later = merged(13, "after-build");
    const commit = (sha, message) => ({ sha, commit: { message } });
    const responses = new Map([
        [`${api}/pulls/11`, newest],
        [`${api}/pulls/10`, first],
        [`${api}/pulls/13`, later],
        [`${api}/commits/other/pulls?per_page=100&page=1`, [later]],
        [`${api}/commits/custom/pulls?per_page=100&page=1`, [custom, { ...custom, base: { ref: "feature" } }]],
    ]);
    const notes = await pullsInBuild(repo, "squash", Date.parse("2026-12-01"), async url => {
        if (url instanceof URL && url.pathname.endsWith("/commits")) {
            assert.equal(url.searchParams.get("sha"), "squash");
            if (url.searchParams.get("page") === "1")
                return [commit("squash", "Newest fix (#11)"), commit("merge", "Merge pull request #10 from a/branch"),
                    ...Array.from({ length: 98 }, (_, i) => commit(`direct-${i}`, "Maintenance"))];
            return [commit("other", "Cherry-pick a change (#13)"), commit("custom", "Custom merge subject")];
        }
        if (String(url).startsWith(`${api}/commits/direct-`)) return [];
        assert.ok(responses.has(String(url)), String(url));
        return responses.get(String(url));
    });
    const dir = fs.mkdtempSync(path.join(os.tmpdir(), "release-changelog-"));
    t.after(() => fs.rmSync(dir, { recursive: true, force: true }));
    const file = path.join(dir, "Changelog.yml");
    fs.writeFileSync(file, "Entries: []\n");
    assert.deepEqual(appendMissing(file, notes).map(e => e.url), [first.html_url, newest.html_url, custom.html_url]);
    assert.deepEqual(appendMissing(file, notes), []);
});
