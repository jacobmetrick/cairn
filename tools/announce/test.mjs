// node tools/announce/test.mjs: made-up releases and a local stand-in for Discord. Posts nothing outside this computer.
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { buildMessage, post, readRelease, readWebhook } from './announce.mjs';

const files = (over = {}) => path => path.endsWith('mod_id.txt') ? '123\n'
  : JSON.stringify({ visibility: 'public', changeNote: '- New: “Ann” @everyone', ...over });
const one = readRelease('playback-v0.59.0', files());
assert.deepEqual(one, { title: 'Cairn Playback 0.59.0', note: '- New: “Ann” @everyone', url: 'https://steamcommunity.com/sharedfiles/filedetails/?id=123' });
for (const bad of ['main', 'playback-v1', '--post', 'recorder-v1.2.3;ls']) assert.throws(() => readRelease(bad, files()), /not a release tag/);
assert.throws(() => readRelease('recorder-v1.0.0', files({ visibility: 'private' })), /not public/);
assert.throws(() => readRelease('recorder-v1.0.0', files({ changeNote: ' ' })), /no change note/);

// A mod's first version: its tag is of the private item, so what is public now counts.
const first = (visibility = 'public') => path => path.startsWith('HEAD:') ? path.endsWith('mod_id.txt') ? '456\n' : path.endsWith('.txt') ? 'What it is.\n' : JSON.stringify({ visibility })
  : path.endsWith('workshop.json') ? JSON.stringify({ visibility: 'private', changeNote: 'First version.' }) : assert.fail(path);
const born = readRelease('sync-v0.1.0', first());
assert.deepEqual(born, { title: 'Cairn Sync 0.1.0', note: 'What it is.', url: 'https://steamcommunity.com/sharedfiles/filedetails/?id=456', first: true });
assert.throws(() => readRelease('sync-v0.1.0', first('private')), /not public/);
assert.match(buildMessage([born, one]).content, /^\*\*New mod: Cairn Sync 0\.1\.0\*\*, and \*\*Cairn Playback 0\.59\.0\*\* are out/);

const two = buildMessage([readRelease('recorder-v1.29.0', files()), one]);
assert.match(two.content, /^\*\*Cairn Recorder 1\.29\.0\*\* and \*\*Cairn Playback 0\.59\.0\*\* are out/);
assert.match(buildMessage([one]).content, / is out/);
assert.deepEqual(two.allowed_mentions, { parse: [] });
assert.doesNotMatch(JSON.stringify(two), /github/i);
assert.throws(() => buildMessage([]), /at least one/);
assert.throws(() => buildMessage([{ ...one, note: 'x'.repeat(4097) }]), /too long/);
assert.throws(() => buildMessage([1, 2].map(() => ({ ...one, note: 'x'.repeat(3500) }))), /too long/);

const good = 'https://discord.com/api/webhooks/123/to-Ken_9';
for (const v of [good, ` ${good}/\n`, good.replace('discord.com', 'discordapp.com'), good.replace('discord.com', 'ptb.discord.com'), good.replace('/api/', '/api/v10/')])
  assert.equal(readWebhook(v), good);
for (const [v, why] of [[undefined, /missing/], [`"${good}"`, /quotes/], [`${good} x`, /space/], ['https://discord.gg/to-Ken_9', /invite/], [`${good}/github`, /github/],
  ['https://discord.com/api/webhooks/123', /cut off/], ['https://discord.com.evil.test/api/webhooks/123/to-Ken_9', /form/], ['https://discord.com/channels/123/456', /channel/], ['to-Ken_9', /not a web address/]])
  assert.throws(() => readWebhook(v), e => why.test(e.message) && !/to-Ken_9|123/.test(e.message));

let got, status = 200;
const server = createServer(async (q, r) => {
  let body = ''; for await (const c of q) body += c;
  got = { url: q.url, body: JSON.parse(body) }; r.writeHead(status).end('{}');
}).listen(0, '127.0.0.1');
await new Promise(r => server.once('listening', r));
const hook = `http://127.0.0.1:${server.address().port}/hook/secret`;
await post(two, hook);
assert.deepEqual(got, { url: '/hook/secret?wait=true', body: two });
status = 404;
await assert.rejects(post(two, hook), e => /HTTP 404/.test(e.message) && !/secret/.test(e.message));
server.closeAllConnections(); await new Promise(r => server.close(r));
await assert.rejects(post(two, hook), e => /no answer/.test(e.message) && !/secret/.test(e.message));
console.log('announce: tests OK');
