// node tools/announce/test.mjs: made-up releases and a local stand-in for Discord. Posts nothing outside this computer.
import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { buildMessage, post, readRelease } from './announce.mjs';

const files = (over = {}) => path => path.endsWith('mod_id.txt') ? '123\n'
  : JSON.stringify({ visibility: 'public', changeNote: '- New: “Ann” @everyone', ...over });
const one = readRelease('playback-v0.59.0', files());
assert.deepEqual(one, { title: 'Cairn Playback 0.59.0', note: '- New: “Ann” @everyone', url: 'https://steamcommunity.com/sharedfiles/filedetails/?id=123' });
for (const bad of ['main', 'playback-v1', '--post', 'recorder-v1.2.3;ls']) assert.throws(() => readRelease(bad, files()), /not a release tag/);
assert.throws(() => readRelease('recorder-v1.0.0', files({ visibility: 'private' })), /not public/);
assert.throws(() => readRelease('recorder-v1.0.0', files({ changeNote: ' ' })), /no change note/);

const two = buildMessage([readRelease('recorder-v1.29.0', files()), one]);
assert.match(two.content, /^\*\*Cairn Recorder 1\.29\.0\*\* and \*\*Cairn Playback 0\.59\.0\*\* are out/);
assert.match(buildMessage([one]).content, / is out/);
assert.deepEqual(two.allowed_mentions, { parse: [] });
assert.doesNotMatch(JSON.stringify(two), /github/i);
assert.throws(() => buildMessage([]), /at least one/);
assert.throws(() => buildMessage([{ ...one, note: 'x'.repeat(4097) }]), /too long/);
assert.throws(() => buildMessage([1, 2].map(() => ({ ...one, note: 'x'.repeat(3500) }))), /too long/);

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
