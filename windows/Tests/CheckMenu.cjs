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
    const attached = await page.evaluate(script);
    assert(attached.active);
    assert.deepEqual(attached.labels, [], 'An attribute-only page has a live observer and no visible labels');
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

    await page.goto(origin + '/ranked/races/123');
    await page.setContent(`
      <div class="毈"><i class="殸"></i>Registered</div>
      <div class="殼">
        <p><strong>Your current best is: 1m 19.062s</strong></p>
        <p>You can keep improving it until the event starts.</p>
      </div>
      <div id="unrelated">Registered</div><strong id="other">Your current best is: 1m 19.062s</strong>`);
    assert.equal((await page.evaluate(script)).section, 'ranked');
    const best = page.locator('.殼 strong');
    assert.equal(await page.locator('.毈').innerText(), '已报名');
    assert.equal(await best.innerText(), '个人最佳圈速：1 分 19.062 秒');
    assert.equal(await page.locator('.殼 p:last-child').innerText(), '开赛前，你还可以继续刷新个人最佳圈速。');
    assert.equal(await page.locator('#unrelated').innerText(), 'Registered');
    assert.equal(await page.locator('#other').innerText(), 'Your current best is: 1m 19.062s');
    for (const [source, translated] of [['1m 09.008s', '1 分 09.008 秒'], ['59.001s', '59.001 秒']]) {
      await best.evaluate((el, time) => { el.firstChild.data = 'Your current best is: ' + time; }, source);
      await render();
      assert.equal(await best.innerText(), '个人最佳圈速：' + translated);
    }
    await page.evaluate(() => globalThis.__r3eHomeZh.stop());
    assert.equal(await best.innerText(), 'Your current best is: 59.001s');
    assert.equal(await page.locator('.毈').innerText(), 'Registered');

    // Each fixture uses the source UI's container and text node boundaries.
    // Identically named drivers, team names and other unrelated text must survive.
    async function checkLabels(route, html, pairs) {
      await page.goto(origin + route);
      await page.setContent(html + '<div id="player">Open</div><div id="team">Top 10</div>');
      const original = await page.locator('body').textContent();
      assert((await page.evaluate(script)).active, route);
      for (const [selector, expected] of pairs)
        assert.deepEqual(await page.locator(selector).allTextContents(), expected, route + ' ' + selector);
      assert.equal(await page.locator('#player').textContent(), 'Open');
      assert.equal(await page.locator('#team').textContent(), 'Top 10');
      await page.evaluate(() => globalThis.__r3eHomeZh.stop());
      assert.equal(await page.locator('body').textContent(), original, 'restore ' + route);
    }
    await checkLabels('/game/menu/main', `
      <div class="坯">Ranked races around the clock</div>
      <div class="覲">Type at least 4 characters to search</div>
      <dialog class="倬"><span class="杩">3 items</span><div class="杄">Track · includes 5 layouts</div></dialog>`, [
      ['.坯', ['全天开放的积分赛']], ['.覲', ['输入至少 4 个字符以搜索']],
      ['.杩', ['3 件商品']], ['.杄', ['赛道 · 含 5 种布局']]
    ]);
    await checkLabels('/ranked/race/daily-sprint/12', `
      <main class="鍴"><div class="毆">Forming grids</div><div class="毆">Open</div>
      <div class="殳">Split 2<strong>of<!-- -->5</strong></div>
      <a class="殰"><span>Registration opens: 20:00</span></a>
      <div class="殊"><div class="毂">Qualification Livery Selection</div></div>
      <div class="殬"><span class="壂">Change car</span></div>
      <div class="碉"><div class="碍">Race 2 Rolling start</div><div class="碛">Yes</div></div>
      <div class="碉"><div class="碍">Qualifying</div><div class="碛">10 min</div></div>
      <div class="碉"><div class="碍">Mandatory pit stop</div><div class="碛">2 tires</div></div>
      <div class="碉"><div class="碍">Setup</div><div class="碛">Open</div></div>
      <div class="碉"><div class="碍">Race 1</div><div class="碛">10laps (~18min)</div></div>
      <div class="殶"><div class="殹">Ballast weight</div><div class="殈">25KG</div></div>
      <div class="残">BOP: 25KG - 98%</div>
      <div class="碢">R2: 15laps (~24min)</div><div class="碢">R: 20min</div>
      <span class="磸">Q: 6min</span><span class="磸">R: 10 laps · ~22min</span>
      <div class="峔"><span>Race length</span><span class="峪">12 LAPS</span></div>
      <div class="峔"><span>Race length</span><span class="峪">30 MIN</span></div>
      <div class="羙"><span class="羖">Round 4</span></div>
      <div class="羏"><div class="羹">Your split</div></div>
      <div class="合 吃"><span>Race 1</span><span>Split 2</span><span>Q: 6min</span></div></main>`, [
      ['.毆', ['正在分组', '开放报名']], ['.殳', ['第 2 组／5']], ['.殰', ['开放报名时间：20:00']],
      ['.毂', ['选择排位赛涂装']], ['.壂', ['更换赛车']],
      ['.碍', ['第 2 场正赛滚动发车', '排位赛', '强制进站', '车辆调校', '第 1 场正赛']],
      ['.碛', ['是', '10 分钟', '更换 2 条轮胎', '开放调校', '10 圈（约 18 分钟）']], ['.殹', ['配重']], ['.殈', ['25KG']],
      ['.残', ['BOP: 25KG - 98%']], ['.碢', ['第 2 场正赛：15 圈（约 24 分钟）', '正赛：20 分钟']],
      ['.磸', ['排位赛：6 分钟', '正赛：10 圈（约 22 分钟）']], ['.峪', ['12 圈', '30 分钟']],
      ['.羖', ['第 4 轮']], ['.羹', ['你的分组']], ['.吃 span', ['Race 1', 'Split 2', 'Q: 6min']]
    ]);
    await checkLabels('/competition/123', `<div class="孺"><span class="壂">1 day 4 h left</span>
      <span class="壂">2 h 8 min left</span><span class="壂">9 min left</span></div>`,
      [['.壂', ['剩余 1 天 4 小时', '剩余 2 小时 8 分钟', '剩余 9 分钟']]]);
    await checkLabels('/users/example/statistics', `
      <div class="肭"><div class="肐"><div class="麷">Regularity</div>
        <dl class="麖"><dt>Days in a row, best</dt><dd>13</dd><dt>Incident points</dt><dd>4</dd></dl></div>
        <div class="合 叩"><span>Top 10</span><span>Beaten</span></div></div>
      <div class="瑶"><span class="壂 壬 売">Ranked</span></div>`, [
      ['.麷', ['活跃度']], ['dt', ['最长连续驾驶天数', '事故分']], ['dd', ['13','4']],
      ['.叩 span', ['前十次数','平均超越比例']], ['.瑶 .壂', ['积分赛']]
    ]);
    await checkLabels('/users/example/achievements', `
      <div class="誓">
        <div class="麺"><div class="楲"><span class="嫝">Monogamy</span></div><div class="楢">Goal</div></div>
        <div class="麺"><div class="楲"><span class="嫝">Polygamy</span></div><div class="楢">Goal</div></div>
        <div class="麺"><div class="楲"><span class="嫝">The perfectionist's curse</span></div><div class="楢">Goal</div></div>
        <div class="麺"><div class="楲"><span class="嫝">Nachtfahrt</span></div><div class="楢">Goal</div></div>
        <div class="麺"><div class="楲"><span class="嫝">Unknown</span></div><div class="楢">Other</div></div>
      </div><div id="nickname">Monogamy</div>`, [
      ['.嫝', ['专一车手','百种搭配','完美主义者的烦恼','深夜飞驰','Unknown']],
      ['.楢', ['驾驶同一辆赛车累计行驶 5,000 公里。','在 100 种不同的赛车与赛道组合中各跑一圈。',
        '在同一场次中重开 25 次，仍未打破自己的最快圈速。','在凌晨 2 点至 4 点之间跑出个人最快圈。','Other']],
      ['#nickname', ['Monogamy']]
    ]);
    await checkLabels('/game/menu/launcher/single-race', `
      <div class="途"><div class="逾">AI Difficulty</div><span class="逘">Overcast</span></div>
      <div class="瑓"><span role="option">Stop and Go</span><span role="option">Drive Through</span></div>`, [
      ['.逾', ['AI 难度']], ['.逘', ['阴天']], ['[role=option]', ['停走处罚','通过维修区处罚']]
    ]);
    await checkLabels('/game-menu/car-setup', `
      <div class="允"><span class="嫝">Steering Lock</span></div>
      <div class="禵"><span class="嫝">Steering Wheel Range: 540°</span></div>`,
      [['.嫝', ['前轮最大转角','方向盘转角范围：540°']]]);

    await page.goto(origin + '/game-menu/garage');
    await page.setContent('<div class="崉"><ul class="侵"><li class="侻">Press return to send message</li></ul></div>');
    assert.equal((await page.evaluate(script)).section, 'garage');
    const hint = 'Press return to send message';
    await page.locator('.崉').evaluate((el, text) => {
      const input = document.createElement('input');
      input.placeholder = text;
      input.value = text;
      el.append(input);
    }, hint);
    await render();
    const input = page.locator('.崉 input');
    assert.equal(await input.getAttribute('placeholder'), '按回车键发送消息');
    assert.equal(await input.inputValue(), hint);
    assert.equal(await page.locator('.侻').innerText(), hint);
    await input.fill('等我一圈');
    await page.evaluate(() => globalThis.__r3eHomeZh.stop());
    assert.equal(await input.getAttribute('placeholder'), hint);
    assert.equal(await input.inputValue(), '等我一圈');

    for (const path of ['/game-menu/garage', '/game-menu/race-monitor', '/game-menu/replay-hud']) {
      await page.goto(origin + path);
      await page.setContent(`
        <div class="合 叩"><span>Best lap</span><span>BoP</span><span>Lap</span></div>
        <div class="合 吃"><span>Points</span><span>25 kg / 98%</span><span>13</span><span>2</span><span>15:44.121</span></div>`);
      assert((await page.evaluate(script)).active);
      const headers = page.locator('.合.叩 span');
      await page.locator('.合.叩').evaluate(row => row.insertAdjacentHTML('beforeend',
        '<span>Points</span><span>Finish time</span>'));
      await render();
      assert.deepEqual(await headers.allTextContents(), ['最快圈速', 'BoP', '圈数', '积分', '完赛用时']);
      assert.deepEqual(await page.locator('.合.吃 span').allTextContents(), ['Points', '25 kg / 98%', '13', '2', '15:44.121']);
      await page.evaluate(() => globalThis.__r3eHomeZh.stop());
      assert.deepEqual(await headers.allTextContents(), ['Best lap', 'BoP', 'Lap', 'Points', 'Finish time']);
    }
    assert.deepEqual(errors, []);
    console.log('PASS pagination, navigation, setup, ranked, competition timers, profile, cart, chat, results and restoration');
  } finally {
    await browser.close();
  }
}

checkMenu().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
