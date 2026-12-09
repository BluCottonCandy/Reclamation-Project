const fs = require("node:fs");
const path = require("node:path");
const yaml = require("js-yaml");

const header = /^[ \t]*(?::cl:|🆑)[ \t]*([^\r\n]*?)[ \t]*\r?$/im;
const changeLine = /^[ \t]*[-*]?[ \t]*(add|remove|tweak|fix):[ \t]*([^\n\r]+)\r?$/gim;

function entryFor(pr) {
    const body = (pr.body ?? "").replace(/<!--[\s\S]*?-->/g, "");
    const match = header.exec(body);
    if (!match) return;

    const changes = [];
    for (const [, kind, text] of body.slice(match.index + match[0].length).matchAll(changeLine)) {
        const type = kind[0].toUpperCase() + kind.slice(1).toLowerCase();
        if (text.trim()) changes.push({ type, message: text.trim() });
    }
    if (changes.length === 0) return;

    return {
        author: match[1].trim() || pr.user.login,
        changes,
        time: new Date(pr.merged_at).toISOString().replace("Z", "0000+00:00"),
        url: pr.html_url,
    };
}

function appendMissing(filename, pulls) {
    const source = fs.readFileSync(filename, "utf8");
    const entries = yaml.load(source).Entries;
    const published = new Set(entries.map(entry => entry.url));
    let id = entries.reduce((max, entry) => Math.max(max, entry.id), 0);
    const added = [];
    const ordered = pulls.filter(pr => pr.merged_at)
        .sort((a, b) => Date.parse(a.merged_at) - Date.parse(b.merged_at) || a.number - b.number);
    for (const pr of ordered) {
        if (published.has(pr.html_url)) continue;
        const entry = entryFor(pr);
        if (!entry) continue;
        added.push({ ...entry, id: ++id });
        published.add(entry.url);
    }

    if (added.length) {
        const block = yaml.dump(added, { lineWidth: -1, noRefs: true });
        if (entries.length) {
            fs.appendFileSync(filename, (source.endsWith("\n") ? "" : "\n") + block);
        } else {
            fs.writeFileSync(filename, "Entries:\n" + block);
        }
    }
    return added;
}

async function recentlyMerged(repository, since, fetchPage) {
    const pulls = [];
    for (let page = 1; ; page++) {
        const url = new URL(`https://api.github.com/repos/${repository}/pulls`);
        url.search = new URLSearchParams({
            state: "closed", base: "main", sort: "updated", direction: "desc",
            per_page: "100", page: String(page),
        });
        const batch = await fetchPage(url);
        for (const pr of batch) {
            if (pr.merged_at && Date.parse(pr.merged_at) >= since) pulls.push(pr);
        }
        if (batch.length < 100 || Date.parse(batch.at(-1).updated_at) < since) return pulls;
    }
}

async function main() {
    const repository = process.env.GITHUB_REPOSITORY;
    const filename = path.resolve(__dirname, "../..", process.env.CHANGELOG_DIR ?? "Resources/Changelog/Changelog.yml");
    const entries = yaml.load(fs.readFileSync(filename, "utf8")).Entries;
    const prefix = `https://github.com/${repository}/pull/`;
    const latest = entries.reduce((time, entry) =>
        entry.url?.startsWith(prefix) ? Math.max(time, Date.parse(entry.time)) : time, 0);
    // Recheck the previous day to catch closely spaced merges appearing out of order.
    const pulls = await recentlyMerged(repository, latest - 86_400_000, async url => {
        const response = await fetch(url, { headers: {
            Accept: "application/vnd.github+json",
            Authorization: `Bearer ${process.env.GITHUB_TOKEN}`,
        } });
        if (!response.ok) throw new Error(`GitHub pull request lookup returned HTTP ${response.status}`);
        return response.json();
    });
    const added = appendMissing(filename, pulls);
    console.log(`Added ${added.length} changelog entries.`);
}

module.exports = { entryFor, appendMissing, recentlyMerged };
if (require.main === module) {
    main().catch(error => { console.error(error.message); process.exitCode = 1; });
}
