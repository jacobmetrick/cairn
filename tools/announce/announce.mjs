// Announces released versions in the Cairn Discord server, through a channel webhook (README.md).
//   node tools/announce/announce.mjs [--post] TAG...      e.g. recorder-v1.29.0 playback-v0.59.0
// Without --post it only prints the message. The webhook's URL comes from DISCORD_WEBHOOK_URL and is never printed.
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

const names = { recorder: 'Cairn Recorder', playback: 'Cairn Playback', sync: 'Cairn Sync', history: 'Cairn History' };
const git = (...args) => execFileSync('git', args, { encoding: 'utf8' });

/**
 * What a release tag holds: the change note and the Workshop item, as they were uploaded. A mod's first version was uploaded as a private item, so its
 * tag has no item number: then the item is the one of the checked out commit, and first/MOD.txt says what the mod is, in place of "First version.".
 */
export function readRelease(tag, show = path => git('show', path.startsWith('HEAD:') ? path : `refs/tags/${path}`)) {
  const m = /^(recorder|playback|sync|history)-v(\d+\.\d+\.\d+)$/.exec(tag);
  if (!m) throw new Error(`"${tag}" is not a release tag, such as playback-v0.59.0`);
  const [, mod, version] = m;
  let { changeNote, visibility } = JSON.parse(show(`${tag}:${mod}/workshop/workshop.json`));
  const first = changeNote?.trim() === 'First version.';
  if (first) {
    changeNote = show(`HEAD:tools/announce/first/${mod}.txt`);
    ({ visibility } = JSON.parse(show(`HEAD:${mod}/workshop/workshop.json`)));
  }
  const item = show(`${first ? 'HEAD' : tag}:${mod}/workshop/mod_id.txt`).trim();
  if (visibility !== 'public') throw new Error(`${tag}: its Workshop item is not public`);
  if (!changeNote?.trim()) throw new Error(`${tag} has no change note`);
  if (!/^\d+$/.test(item)) throw new Error(`${tag}: no Workshop item number`);
  return { title: `${names[mod]} ${version}`, note: changeNote.trim(), url: `https://steamcommunity.com/sharedfiles/filedetails/?id=${item}`, ...(first && { first }) };
}

/** The Discord message: one box per mod, linking only to the Workshop. */
export function buildMessage(releases) {
  if (!releases.length) throw new Error('name at least one release tag');
  const embeds = releases.map(r => ({ title: r.title, url: r.url, description: r.note, color: 0x8fa3ad }));
  // Discord's limits: 4096 characters in a description, 6000 in all boxes together. A cut note would mislead, so refuse.
  if (embeds.some(e => e.description.length > 4096) || embeds.reduce((n, e) => n + e.title.length + e.description.length, 0) > 6000)
    throw new Error('the change notes are too long for one Discord message: announce the mods one at a time');
  return {
    username: 'Cairn',
    content: `${releases.map(r => `**${r.first ? 'New mod: ' : ''}${r.title}**`).join(releases.some(r => r.first) ? ', and ' : ' and ')} ${releases.length > 1 ? 'are' : 'is'} out on the Steam Workshop. Steam updates subscribed mods by itself.`,
    embeds,
    allowed_mentions: { parse: [] },   // a note can never ping anyone
  };
}

/** The webhook address, or an error that says what is wrong with it without repeating any of it: the run's log is public. */
export function readWebhook(value) {
  const v = (value ?? '').trim();
  const m = /^https:\/\/(?:(?:ptb|canary)\.)?discord(?:app)?\.com\/api\/(?:v\d+\/)?webhooks\/(\d+)\/([\w-]+)\/?$/.exec(v);
  if (m) return `https://discord.com/api/webhooks/${m[1]}/${m[2]}`;
  const why = !v ? 'is missing or empty'
    : /\s/.test(v) ? 'has a space or line break inside it: save only the address'
    : /^["'<]/.test(v) ? 'has quotes or brackets around it: save only the address'
    : /^DISCORD_WEBHOOK_URL/.test(v) ? 'holds its own name too: save only the address'
    : /discord\.gg|\/invite\//.test(v) ? 'is a server invite, not a webhook'
    : /\/channels\//.test(v) ? 'is a link to a channel, not a webhook'
    : /\/webhooks\/\d+\/[\w-]+\/(github|slack)/.test(v) ? 'ends in /github or /slack: leave that out'
    : /\/webhooks\/\d+\/?$/.test(v) ? 'is cut off: the part after the number is missing'
    : /\/webhooks\//.test(v) ? 'is a webhook address in a form this script does not know'
    : /^https?:/.test(v) ? 'is a web address, but not of a Discord webhook'
    : 'is not a web address';
  throw new Error(`the secret DISCORD_WEBHOOK_URL ${why} (tools/announce/README.md). Nothing was posted`);
}

export async function post(message, webhook) {
  let r;
  try {
    // wait=true: Discord answers with the message once it is really there.
    r = await fetch(`${webhook}?wait=true`, {
      method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify(message),
      redirect: 'error', signal: AbortSignal.timeout(30_000),
    });
  } catch { throw new Error('no answer from Discord: look in the channel before trying again, it may be posted'); }
  if (!r.ok) throw new Error(`Discord refused the message: HTTP ${r.status}`);
}

async function main(args) {
  const send = args.includes('--post');
  const tags = [...new Set(args.filter(a => a !== '--post').flatMap(a => a.split(/[\s,]+/)).filter(Boolean))];
  const message = buildMessage(tags.map(t => readRelease(t)));
  console.log([message.content, ...message.embeds.map(e => `\n${e.title}\n${e.url}\n${e.description}`)].join('\n'));
  if (!send) return console.log('\nannounce: a preview, nothing posted');
  await post(message, readWebhook(process.env.DISCORD_WEBHOOK_URL));
  console.log('\nannounce: posted');
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href)
  main(process.argv.slice(2)).catch(e => { console.error(`announce: ${e.message}`); process.exitCode = 1; });
