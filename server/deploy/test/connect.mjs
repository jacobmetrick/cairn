// connect.mjs ADDRESS CODE USER [OTHER]: signs in at Authelia as USER, or first as OTHER and then with "Use another account", and connects.
import { chromium } from 'playwright-core';
const [address, code, user, other] = process.argv.slice(2);
const browser = await chromium.launch({ channel: 'chrome' });
const page = await (await browser.newContext({ ignoreHTTPSErrors: true })).newPage();
page.setDefaultTimeout(30000);
const signIn = async name => {
  await page.fill('#username-textfield', name);
  await page.fill('#password-textfield', process.env.FIRST_PASSWORD);
  await page.click('#sign-in-button');
  await page.waitForSelector('#who');
  if ((await page.textContent('#who')) !== name) throw new Error('the page names somebody else');
};
try {
  await page.goto(address);
  await signIn(other ?? user);
  if (other) {
    await page.click('#other');
    await page.waitForSelector('#username-textfield');
    await signIn(user);
  }
  if ((await page.textContent('#code')) !== code) throw new Error('the page shows another code');
  if (process.env.ADMIN) await page.check('#admin');
  await page.screenshot({ path: 'page.png' });
  await page.click('#connect');
  await page.waitForSelector('text=is connected as');
  console.log(`connected ${user}`);
} catch (e) {
  await page.screenshot({ path: 'failed.png' });
  console.error(e.message.split('\n')[0], 'at', page.url().split('?')[0]);
  process.exitCode = 1;
}
await browser.close();
