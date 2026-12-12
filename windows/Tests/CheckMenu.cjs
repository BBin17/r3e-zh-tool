const assert = require('node:assert/strict');
const fs = require('node:fs');
const path = require('node:path');
const { chromium } = require('playwright');

async function checkMenu() {
  const script = fs.readFileSync(path.join(process.env.R3E_TEST_OUTPUT, 'overlay-test.js'), 'utf8');
  const browser = await chromium.launch({ executablePath: process.env.CHROME_PATH });
  try {
    const page = await browser.newPage({ offline: true });
    const errors = [];
    page.on('pageerror', error => errors.push(error.message));
    await page.route('**/*', route => route.fulfill({
      contentType: 'text/html',
      body: '<body><button aria-label="1 of 3"></button><div id="a"></div><div id="b"></div></body>'
    }));
    const origin = 'https://game.raceroomracing.com';
    await page.goto(origin + '/store');
    await page.evaluate(() => {
      window.roots = [];
      const walker = document.createTreeWalker;
      document.createTreeWalker = function (root, ...args) {
        window.roots.push(root.nodeName);
        return walker.call(this, root, ...args);
      };
    });
    assert((await page.evaluate(script)).active);
    const render = () => page.evaluate(async () => {
      for (let i = 0; i < 4; ++i) await new Promise(requestAnimationFrame);
    });
    const labels = () => page.locator('button').evaluateAll(nodes => nodes.map(n => n.getAttribute('aria-label')));
    await render();
    assert.deepEqual(await labels(), ['第 1 项，共 3 项']);
    await page.evaluate(() => document.querySelector('button').setAttribute('aria-label', '2 of 3'));
    await render();
    assert.deepEqual(await labels(), ['第 2 项，共 3 项']);
    assert.deepEqual(await page.evaluate(() => window.roots), ['BODY', 'BUTTON']);
    await page.evaluate(() => {
      document.querySelector('#a').innerHTML = '<button aria-label="3 of 3"></button>';
      document.querySelector('#b').innerHTML = '<button aria-label="1 of 3"></button>';
    });
    await render();
    assert.deepEqual(await labels(), ['第 2 项，共 3 项', '第 3 项，共 3 项', '第 1 项，共 3 项']);
    await page.evaluate(() => {
      history.pushState({}, '', '/game/menu/main');
      document.querySelector('#a').innerHTML = '<div class="坯">Single Race</div>';
    });
    await render();
    await page.evaluate(() => { document.querySelector('#b').textContent = 'Spa 1995'; });
    await render();
    assert.equal(await page.locator('#a').innerText(), '单场比赛');
    await page.evaluate(() => globalThis.__r3eHomeZh.stop());
    assert.equal(await page.locator('#a').innerText(), 'Single Race');
    assert.deepEqual(await labels(), ['2 of 3']);

    await page.goto(origin + '/game/menu/launcher/single-race/track/v13743');
    await page.setContent(`
      <div class="虹"><a class="紴">Clear filter</a></div>
      <div class="譋">United Kingdom · 2 versions · 2 layouts</div>
      <div class="樇"><a class="紴">Add to favourites</a></div>
      <span class="樯">DTM 2026 · 496hp · 1396kg with driver · 4.0L · RWD</span>
      <b class="樍">3 liveries</b>
      <div class="皆"><dl><dt>Track</dt><dd>Permanent Circuit · clockwise</dd>
        <dd>short · FIA grade 2</dd><dd>easy · very hard to pass on</dd><dd>BTCC, DTM</dd></dl></div>
      <div class="皼"><span class="壂">Max 34 cars</span></div>
      <div class="謈"><span>Race - 1 lap</span><span>10 laps</span></div>
      <div class="途"><div class="逑">Depends on Race Length Type</div></div>
      <div class="铞"><span>Pick layout</span></div>
      <div class="皱"><span>Fawkham, Kent, United Kingdom</span></div>`);
    const before = await page.locator('body').innerText();
    assert((await page.evaluate(script)).active);
    const text = await page.locator('body').innerText();
    for (const term of ['清除筛选', '英国', '2 种布局', '加入收藏', '496 马力', '1396 公斤（含车手）',
      '后轮驱动', '3 款涂装', '顺时针', '正赛 - 1 圈', '10 圈', '取决于比赛长度单位', '选择布局',
      '最多 34 辆赛车', '很难超车', 'BTCC, DTM', 'DTM 2026', 'Fawkham, Kent']) assert(text.includes(term), term);
    await page.evaluate(() => globalThis.__r3eHomeZh.stop());
    assert.equal(await page.locator('body').innerText(), before);
    assert.deepEqual(errors, []);
    console.log('PASS pagination, incremental updates, navigation, race setup and restoration');
  } finally {
    await browser.close();
  }
}

checkMenu().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
