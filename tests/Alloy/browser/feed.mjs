import assert from 'node:assert/strict';
import { setTimeout as delay } from 'node:timers/promises';
import { chromium, firefox } from 'playwright';

const [origin, major, draftEditUrl] = process.argv.slice(2);
const cms = major === '12' ? '/EPiServer' : '/Optimizely';
const settings = major === '12' ? 'EPiServer.Cms.UI.Admin' : 'Settings';
const job = '7f803ff7-fe55-49b9-b8d0-bee5b8fceda9';
const initialTitles = ['Introducing Alloy Plan', 'Meet Alloy Track'];
const publishedTitles = ['Field notes', ...initialTitles];
const articleText = {
    'Introducing Alloy Plan': 'Planning together across teams.',
    'Meet Alloy Track': 'A closer look at project tracking.',
    'Field notes': 'Revised field notes from the Alloy editorial desk.'
};

async function discover(page) {
    await page.goto('/');
    await page.getByRole('heading', { name: 'Alloy', exact: true }).waitFor();
    await page.getByRole('link', { name: 'Alloy News' }).click();
    await page.getByRole('heading', { name: 'Alloy News' }).waitFor();
    const archive = page.url();
    const subscribe = page.getByRole('link', { name: 'Subscribe to Alloy News' });
    const feed = await subscribe.evaluate(anchor => anchor.href);
    assert.equal(new URL(feed).origin, new URL(origin).origin);
    assert.match(new URL(feed).pathname, /\/news\/updates\/rss\/?$/);
    const alternate = page.locator('head link[rel="alternate"][type="application/rss+xml"]');
    assert.equal(await alternate.getAttribute('href'), feed);
    assert.equal(await alternate.getAttribute('title'), 'Alloy News');
    return { archive, feed };
}

async function readFeed(page, url) {
    return page.evaluate(async url => {
        const response = await fetch(url, { cache: 'no-store' });
        if (!response.ok) return { status: response.status };
        const doc = new DOMParser().parseFromString(await response.text(), 'application/xml');
        const child = (parent, name) => parent.querySelector(':scope > ' + name)?.textContent;
        const channel = doc.querySelector('rss > channel');
        return {
            status: response.status, type: response.headers.get('Content-Type'),
            error: doc.querySelector('parsererror')?.textContent,
            version: doc.documentElement.getAttribute('version'),
            title: channel && child(channel, 'title'), link: channel && child(channel, 'link'),
            items: [...doc.querySelectorAll('channel > item')].map(item => ({
                title: child(item, 'title'), link: child(item, 'link'), guid: child(item, 'guid'),
                date: child(item, 'pubDate'), description: child(item, 'description')
            }))
        };
    }, url);
}

async function expectFeed(page, { feed, archive }, titles, waitForJob = false) {
    let result = await readFeed(page, feed);
    const deadline = Date.now() + 45000;
    while (waitForJob && result.items?.length !== titles.length && Date.now() < deadline) {
        await delay(350);
        result = await readFeed(page, feed);
    }
    assert.equal(result.status, 200, 'The scheduled job must store a readable feed');
    assert.match(result.type, /xml/);
    assert.equal(result.error, undefined);
    assert.equal(result.version, '2.0');
    assert.equal(result.title, 'Alloy News');
    assert.equal(result.link, archive);
    assert.deepEqual(result.items.map(item => item.title), titles, 'Published articles in publication order');
    assert.equal(new Set(result.items.map(item => item.guid)).size, titles.length);
    return result.items;
}

async function visitArticles(page, items) {
    for (const item of items) {
        assert.ok(item.guid);
        assert.ok(Number.isFinite(Date.parse(item.date)), item.title);
        assert.equal(new URL(item.link).origin, new URL(origin).origin);
        const response = await page.goto(item.link);
        assert.equal(response.status(), 200, item.link);
        await page.getByRole('heading', { name: item.title, exact: true }).waitFor();
        await page.getByText(articleText[item.title], { exact: true }).waitFor();
        if (initialTitles.includes(item.title)) {
            assert.match(item.description, /<strong>Alloy field lab<\/strong>/, 'Server-rendered editorial block');
            await page.getByText('Alloy field lab', { exact: true }).waitFor();
        }
        assert.equal(await page.locator('link[type="application/rss+xml"]').count(), 0);
    }
}

async function waitForPublishedArticle(visitor, url) {
    const deadline = Date.now() + 30000;
    let response;
    do {
        response = await visitor.goto(url);
        if (response.status() === 200 && await visitor.getByRole('heading', { name: 'Field notes' }).isVisible()
            && await visitor.getByText(articleText['Field notes'], { exact: true }).isVisible()) {
            return;
        }
        await delay(350);
    } while (Date.now() < deadline);
    assert.fail(`Publication did not reach the visitor: HTTP ${response.status()} at ${visitor.url()} — ${await visitor.locator('body').innerText()}`);
}

async function startJob(editor) {
    await editor.goto(`${cms}/${settings}/default#/ScheduledJobs/detailScheduledJob/${job}`);
    await editor.getByText('DavidHome - RSS Feed Generator', { exact: true }).last().waitFor();
    await editor.getByRole('button', { name: 'Start', exact: true }).click();
}

async function readReport(editor, previousId) {
    await editor.getByRole('button', { name: 'Start', exact: true }).waitFor();
    await editor.getByText('History', { exact: true }).first().click();
    const rows = editor.getByRole('row').filter({ hasText: 'RSS feeds generated: 1. Storage writes: 1.' });
    const row = previousId ? rows.filter({ hasNotText: previousId }).first() : rows.first();
    await row.getByRole('cell', { name: 'Succeeded', exact: true }).waitFor();
    const link = row.getByRole('link', { name: 'View logs (AzureBlob)' });
    const id = new URL(await link.getAttribute('href'), origin).searchParams.get('id');
    assert.ok(id && id !== previousId, 'Each run must have its own log');
    const [report] = await Promise.all([editor.context().waitForEvent('page'), link.click()]);
    try {
        await report.setViewportSize({ width: 1660, height: 1200 });
        await report.locator('#jl-status').filter({ hasText: 'Succeeded' }).waitFor();
        await report.locator('#jl-details').filter({ hasText: id }).waitFor();
        const lines = report.locator('#jl-editor .monaco-editor .view-lines');
        await lines.filter({ hasText: 'Generating RSS feeds' }).waitFor();
        await lines.filter({ hasText: 'Discovered RSS container NewsPage' }).waitFor();
        await lines.filter({ hasText: 'Built RSS feed' }).waitFor();
        await lines.filter({ hasText: 'BlobRssFeedStorageProvider' }).waitFor();
        await lines.filter({ hasText: 'has been saved successfully' }).waitFor();
        const text = await lines.innerText();
        await lines.click({ position: { x: 30, y: 8 } });
        await report.keyboard.type('edit-attempt');
        await report.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        assert.equal(await lines.innerText(), text, 'Stored job logs must be read-only');
        return id;
    } finally {
        await report.close();
    }
}

async function publishDraft(editor) {
    await editor.goto(draftEditUrl);
    if (major === '12') {
        await editor.getByRole('button', { name: 'All Properties', exact: true }).click();
    }
    const body = editor.frameLocator('iframe.tox-edit-area__iframe').locator('body');
    await body.fill(articleText['Field notes']);
    await body.press('Tab');
    await editor.getByRole('button', { name: /^Publish\??$/ }).click();
    await editor.getByRole('menu').getByRole('button', { name: 'Publish', exact: true }).click();
}

const chrome = await chromium.launch({ executablePath: process.env.ALLOY_CHROMIUM_PATH });
try {
    const visitor = await chrome.newPage({ baseURL: origin });
    const editor = await chrome.newPage({ baseURL: origin });
    const links = await discover(visitor);
    const draftUrl = new URL('field-notes/', links.archive).href;
    const status = url => visitor.evaluate(async url => (await fetch(url, { cache: 'no-store' })).status, url);
    assert.equal(await status(links.feed), 404, 'New site has no stored RSS');
    assert.equal(await status(draftUrl), 404, 'Unpublished article is private');

    await editor.goto(cms + '/CMS');
    await editor.getByRole('textbox', { name: 'Name' }).fill('alloy-editor');
    await editor.getByLabel('Password', { exact: true }).fill(process.env.Alloy__EditorPassword);
    await editor.getByRole('button', { name: 'Log in' }).click();
    await editor.waitForURL(url => !url.pathname.toLowerCase().includes('/util/login'));

    await startJob(editor);
    const first = await expectFeed(visitor, links, initialTitles, true);
    const firstRun = await readReport(editor);
    await visitArticles(visitor, first);
    console.log(`CMS ${major} Chromium ${chrome.version()}: discovery, initial generation, rendered block and article links passed.`);

    await publishDraft(editor);
    await waitForPublishedArticle(visitor, draftUrl);
    const stale = await expectFeed(visitor, links, initialTitles);
    assert.deepEqual(stale, first, 'Publishing must leave the stored snapshot intact until regeneration');
    await startJob(editor);
    await visitArticles(visitor, await expectFeed(visitor, links, publishedTitles, true));
    await readReport(editor, firstRun);
    console.log(`CMS ${major} Chromium: separate read-only Monaco reports for both RSS runs passed.`);
    console.log(`CMS ${major} Chromium: native draft publication, previous snapshot and regenerated RSS passed.`);
} finally {
    await chrome.close();
}

const gecko = await firefox.launch();
try {
    const reader = await gecko.newPage({ baseURL: origin });
    const links = await discover(reader);
    const subscription = reader.getByRole('link', { name: 'Subscribe to Alloy News' });
    const [response] = await Promise.all([
        reader.waitForResponse(response => response.url() === links.feed),
        subscription.click()
    ]);
    assert.equal(response.status(), 200);
    await visitArticles(reader, await expectFeed(reader, links, publishedTitles));
    console.log(`CMS ${major} Firefox ${gecko.version()}: RSS subscription, published items and article navigation passed.`);
} finally {
    await gecko.close();
}
