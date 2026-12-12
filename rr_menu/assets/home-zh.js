((chartsOnly) => {
  const config = /* TRANSLATIONS */;
  const key = '__r3eHomeZh';
  const nav = 'nav a.紴';
  const excluded = 'script, style, noscript, textarea, input, [contenteditable]';
  const homeRoutes = new Set(['/game/menu/main', '/game/menu/game_modes']);
  const rankingRoutes = new Set(['/leaderboard', '/my-lap-times', '/leaderboard-rankings', '/multiplayer-rankings']);
  const storeRoutes = !chartsOnly && new RegExp(`^(?:${config.store.route})$`);
  const competitionRoutes = !chartsOnly && new RegExp(`^(?:${config.competitions.route})$`);
  const translatedText = new Map();
  const translatedAttributes = new Map();
  const tyreValues = new Map();
  let lastSection;
  let stopped = false;
  let queued = false;

  // The catalog keys pair FNV-1a and Jenkins one-at-a-time over UTF-16 code
  // units. Their case-sensitive fingerprints are checked for catalog collisions.
  function textKey(text) {
    let fnv = 2166136261;
    let jenkins = 0;
    for (let i = 0; i < text.length; i++) {
      const unit = text.charCodeAt(i);
      fnv = Math.imul(fnv ^ unit, 16777619);
      jenkins += unit;
      jenkins += jenkins << 10;
      jenkins ^= jenkins >>> 6;
    }
    jenkins += jenkins << 3;
    jenkins ^= jenkins >>> 11;
    jenkins += jenkins << 15;
    return (fnv >>> 0).toString(16).padStart(8, '0') + (jenkins >>> 0).toString(16).padStart(8, '0');
  }

  if (chartsOnly) {
    const chartKey = '__r3eFfbChartZh';
    const prototype = globalThis.CanvasRenderingContext2D?.prototype;
    if (!prototype || globalThis[chartKey]) return;

    const originalFill = prototype.fillText;
    const originalMeasure = prototype.measureText;
    const seatCanvas = '.撑 > .飓 > canvas.飞';

    function seatLabel(text) {
      return config.seat[textKey(text)] ?? text;
    }

    function feedbackLabel(text) {
      const label = config.feedback[textKey(text)];
      if (label) return label;
      const floor = /^(?<label>.{6})(?<value>\d+(?:\.\d+)?)%$/.exec(text)?.groups;
      if (floor && textKey(floor.label) === '50b844072597b1b3') {
        return config.feedback['50b844072597b1b3'].replace('{percentage}', floor.value);
      }
      return text;
    }

    function fillText(text, ...args) {
      if (typeof text === 'string') {
        const canvas = this.canvas;
        if (canvas.matches?.(seatCanvas)) text = seatLabel(text);
        else if (canvas.matches?.('[data-ffb-instrument] canvas')) text = feedbackLabel(text);
      }
      return originalFill.call(this, text, ...args);
    }

    function measureText(text) {
      // The seat panel uses the measured hint widths to place the next hint.
      if (typeof text === 'string' && this.canvas.matches?.(seatCanvas)) text = seatLabel(text);
      return originalMeasure.call(this, text);
    }

    prototype.fillText = fillText;
    prototype.measureText = measureText;
    globalThis[chartKey] = {
      stop() {
        if (prototype.fillText === fillText) prototype.fillText = originalFill;
        if (prototype.measureText === measureText) prototype.measureText = originalMeasure;
        delete globalThis[chartKey];
      },
    };
    return;
  }

  // Capture the shape of a dynamic label, then check each fixed fragment by
  // key. The remaining captures preserve the original runtime values.
  function matchLabel(text, shape, fragments) {
    const groups = shape.exec(text)?.groups;
    if (!groups) return null;
    for (const [name, key] of Object.entries(fragments)) {
      const actual = textKey(groups[name]);
      if (Array.isArray(key) ? !key.includes(actual) : key !== actual) return null;
    }
    return groups;
  }

  // A drive count can be embedded in a longer label. The keyed fragments
  // include their spacing, and the outside word boundaries are ASCII.
  function replaceCount(text, before, after, render) {
    let result = '';
    let end = 0;
    for (const match of text.matchAll(/\b(\d+)\b/g)) {
      const countEnd = match.index + match[0].length;
      const start = before ? match.index - before[0] : match.index;
      if (start < end || (start > 0 && /\w/.test(text[start - 1]))) continue;
      if (before && textKey(text.slice(start, match.index)) !== before[1]) continue;
      const suffix = after.find(([length, key]) =>
        countEnd + length <= text.length && !/\w/.test(text[countEnd + length] ?? '') &&
        textKey(text.slice(countEnd, countEnd + length)) === key);
      if (!suffix) continue;
      result += text.slice(end, start) + render(match[1]);
      end = countEnd + suffix[0];
    }
    return result + text.slice(end);
  }

  const driveCounts = [
    [null, [[5, '32ab9c91ad258756'], [4, 'b0da4fb88de26258']], count => `${count} 圈`],
    [[4, '154b49db5fd0cc04'], [[5, '3cb8d07c4a5d28b9']], count => `最多 ${count} 辆赛车`],
    [null, [[14, '390da2c6f040861c']], count => `每轮 ${count} 分钟`],
    [null, [[4, '34aaa379e981c8a8']], count => `${count} 分钟`],
    [null, [[8, '83449e527d83da98'], [7, '2891a3d59df9ea01']], count => `${count} 位车手`],
    [null, [[7, '459de80a45655aa1'], [6, '9056267d23c7e147']], count => `${count} 轮`],
    [null, [[5, '3cb8d07c4a5d28b9'], [4, '92d72b6794d3ac18']], count => `${count} 辆赛车`],
    [null, [[7, 'd405cf8be5288da4']], count => `${count} 座赛道`],
    [null, [[9, '1435ba7021e40add'], [7, '364410a4a37404e7']], count => `${count} 款涂装`],
    [null, [[9, '4fb155b6c0561b83']], count => `${count} 个版本`],
  ];
  const drivePhases = new Set(['ec65ee9085389428', 'aae2185035b44d12', '0ee9a1b8ca06b173']);
  const setupNumbers = new Set([
    'b11123dc5d31bfeb', 'd889e2378e411f67', '8796e4504119f1cd', '993ce056c75dbfe9', 'd4460b475cf87f4f',
    '807c21f65f2d5bb1', '79bfc757e85e8f3d',
  ]);
  const steeringRanges = new Set(['585e2a05d942fbe4', '3ce7912c7cc058e7', '37a80a2d2e4755e0']);
  const durationUnits = {
    ['abf8d4dd7437b693']: '秒', ['66b6cdea1ed681a8']: '秒', ['38e70f69bad25d99']: '分钟', ['adbcc5eeefe54f14']: '分钟',
    ['b6032c0f5fab3980']: '小时', ['02ff07349714b291']: '小时', ['54607cea3f029fa9']: '圈', ['6ce424dbbcd4f722']: '圈',
  };
  const windDirections = {
    ['cb0c01d191aca343']: '北', ['37e67bfc3abe1d4c']: '东北', ['c00bf080c8cc9186']: '东', ['5c028b2577f29250']: '东南',
    ['d60c1322ca8b9500']: '南', ['6a02a12fb7f19199']: '西南', ['d20c0cd611f523d2']: '西', ['29e665f2acf801b2']: '西北',
  };
  const monthNumber = new Map(
    ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec']
      .map((month, index) => [month, index + 1]),
  );
  const weekdays = { Mon: '周一', Tue: '周二', Wed: '周三', Thu: '周四', Fri: '周五', Sat: '周六', Sun: '周日' };
  const raceDurationUnits = {
    h: '小时', m: '分钟', s: '秒', min: '分钟', minute: '分钟', minutes: '分钟', lap: '圈', laps: '圈',
  };

  function rankedDetails(parent, text) {
    if (parent.closest('.鍴 a.殰') && text.startsWith('Registration opens: ')) {
      return '开放报名时间：' + text.slice('Registration opens: '.length);
    }
    if (parent.matches('.殳')) {
      const split = /^Split (\d+)$/.exec(text);
      if (split) return '第 ' + split[1] + ' 组';
    }
    if (parent.matches('.殳 > strong') && text === 'of') return '／';
    if (parent.matches('.碉 > .碍')) {
      const race = /^Race (\d+)( Rolling start)?$/.exec(text);
      if (race) return '第 ' + race[1] + ' 场正赛' + (race[2] ? '滚动发车' : '');
    }
    if (parent.matches('.峔 > .峪')) {
      const length = /^(\d+) (LAPS|MIN)$/.exec(text);
      if (length) return length[1] + (length[2] === 'LAPS' ? ' 圈' : ' 分钟');
    }
    if (parent.matches('.碢, .磸, .碉 > .碛')) {
      const session = /^(?:(Q|R\d*): )?(\d+)\s*(min|laps?)(?: \(~(\d+)min\)| · ~(\d+)min)?$/.exec(text);
      if (session) {
        const [, mode, count, unit, estimate, tableEstimate] = session;
        const phase = !mode ? '' : mode === 'Q' ? '排位赛：' : mode === 'R' ? '正赛：' :
          '第 ' + mode.slice(1) + ' 场正赛：';
        const minutes = estimate ?? tableEstimate;
        return phase + count + (unit === 'min' ? ' 分钟' : ' 圈') + (minutes ? '（约 ' + minutes + ' 分钟）' : '');
      }
    }
    if (parent.matches('.殼 > p > strong')) {
      const best = matchLabel(text, /^(?<label>.+?:)\s+(?:(?<minutes>\d+)m\s+)?(?<seconds>\d{2}\.\d{3})s$/,
        { label: 'c974ed4d37ef7fd0' });
      if (best) return `个人最佳圈速：${best.minutes ? best.minutes + ' 分 ' : ''}${best.seconds} 秒`;
    }
    if (parent.matches('.殦 .殩')) {
      return config.store.text[textKey(text.replace(/\s+/g, ' '))] ?? null;
    }
    if (parent.matches('.磕, .磸, .碛, .纠') || parent.closest('.鏳')) {
      const duration = /^(?<race>R: )?(?<time>\d+\s*(?:minutes?|min|laps?|[hms])(?:\s+\d+\s*[ms]){0,2})$/.exec(text)?.groups;
      if (duration) {
        const time = duration.time.replace(/(\d+)\s*([a-z]+)/g, (_, number, unit) => `${number} ${raceDurationUnits[unit]}`);
        return duration.race ? `正赛：${time}` : time;
      }
    }
    if (parent.matches('.纊, .羨, .潪, .羙 > .羖')) {
      const round = /^Round (\d+)(?: · (Current round|Round closed|Upcoming))?$/.exec(text);
      if (round) {
        const state = { 'Current round': '当前轮次', 'Round closed': '本轮已结束', Upcoming: '即将开始' }[round[2]];
        return `第 ${Number(round[1])} 轮` + (state ? ` · ${state}` : '');
      }
    }
    if (parent.matches('.纙, .潐 .嫝')) {
      const frequency = /^Every (\d+) hours?$/.exec(text);
      if (frequency) return `每 ${frequency[1]} 小时`;
      const daily = /^Daily · (\d{2}:\d{2}(?: & \d{2}:\d{2})*)$/.exec(text);
      if (daily) return `每日 · ${daily[1].replaceAll(' & ', '、')}`;
    }
    if (parent.closest('.鐇, .纘, .潔') || parent.matches('.潈')) {
      const formatted = text.replace(/\b(?:(Mon|Tue|Wed|Thu|Fri|Sat|Sun) )?(\d{1,2}) ([A-Z][a-z]{2})\b/g,
        (source, dayOfWeek, day, month) => monthNumber.has(month)
          ? `${monthNumber.get(month)} 月 ${day} 日${dayOfWeek ? `（${weekdays[dayOfWeek]}）` : ''}` : source);
      if (formatted !== text) return formatted;
    }
    if (parent.matches('.毙')) {
      const year = /^Program (\d{4})$/.exec(text);
      if (year) return `${year[1]} 年赛事安排`;
    }
    if (parent.matches('.衉')) {
      const rating = /^(Rating|Reputation): (\d+(?:\.\d+)?)$/.exec(text);
      if (rating) return `${rating[1] === 'Rating' ? '积分' : '信誉'}：${rating[2]}`;
    }
    if (parent.matches('.羡')) {
      const progress = /^of (\d+) rounds? completed$/.exec(text);
      if (progress) return `／ ${progress[1]} 轮已完成`;
    }
    if (parent.matches('.羓, .翂') && /^(?:st|nd|rd|th)$/i.test(text)) return '名';
    if (parent.matches('.殈')) {
      const place = /^(.+), ([^,]+)$/.exec(text);
      const country = config.leaderboards.countries[textKey(place?.[2] ?? text)];
      // Let the country wrap as one unit in the narrow location column.
      if (country) return place ? `${place[1]}，${Array.from(country).join('\u2060')}` : country;
    }
    return null;
  }

  function translateMenuDetails(section, parent, text, id) {
    if (parent.matches('.铞 > .铒') && /^enter$/i.test(text)) return '回车';
    if (parent.matches('.覲')) {
      const minimum = /^Type at least (\d+) characters to search$/.exec(text);
      if (minimum) return '输入至少 ' + minimum[1] + ' 个字符以搜索';
      const empty = /^No results for "([\s\S]*)"$/.exec(text);
      if (empty) return `未找到与“${empty[1]}”相关的结果`;
      if (text === 'Searching…') return '正在搜索…';
    }
    if (parent.matches('dialog.倬 .杩')) {
      const items = /^(\d+) items$/.exec(text);
      if (items) return items[1] + ' 件商品';
    }
    if (parent.matches('dialog.倬 .杄')) {
      const layouts = /^Track · includes (\d+) layouts$/.exec(text);
      if (layouts) return '赛道 · 含 ' + layouts[1] + ' 种布局';
    }
    if ((section === 'leaderboards' && parent.matches('.违.迹')) ||
        (section === 'profile' && parent.matches('.謩 .狱'))) {
      const top = /^Top ([\d.]+)%$/i.exec(text);
      if (top) return `前 ${top[1]}%`;
    }
    if (section === 'profile' && parent.matches('.謩 .狱')) {
      const reputation = /^Reputation (\d+)$/.exec(text);
      if (reputation) return `信誉 ${reputation[1]}`;
      const rate = /^([\d.]+)% (finished|clean)$/.exec(text);
      if (rate) return rate[2] === 'finished' ? `已完赛 ${rate[1]}%` : `干净圈 ${rate[1]}%`;
    }
    if (section === 'profile' && parent.closest('a.鴊[href$="/races"]')) {
      if (parent.matches('.鴵') && /^P\d+$/.test(text)) return `第 ${text.slice(1)} 名`;
      if (parent.matches('.鴋') && /^of [\d,]+$/.test(text)) return `共 ${text.slice(3)} 人`;
      if (parent.matches('.鴉')) {
        const parts = text.split(' · ');
        if (parts.length >= 2) {
          const date = parts.pop();
          const mode = parts.pop();
          const modes = {Ranked: '积分赛', Community: '社区比赛', 'Single player': '单人模式'};
          const relative = /^(\d+) (second|minute|hour|day|week|month|year)s? ago$/.exec(date);
          const units = {second:'秒', minute:'分钟', hour:'小时', day:'天', week:'周', month:'个月', year:'年'};
          const when = relative ? `${relative[1]} ${units[relative[2]]}前` :
            ({today:'今天', yesterday:'昨天', 'last week':'上周', 'last month':'上月', 'last year':'去年', now:'刚刚'})[date.toLowerCase()] ?? date;
          return [...parts, modes[mode] ?? mode, when].join(' · ');
        }
      }
    }
    if (section === 'ranked') return rankedDetails(parent, text);

    const ranking = section === 'competitions' || section === 'leaderboards' || section === 'profile';
    if ((ranking && parent.closest('.瑵[class*="value-"], .瑸 button > .瑐')) ||
        (section === 'settings' && parent.closest('form.详 .瑓 :is(.瑐, .瑵[class*="value-"])'))) {
      const country = config.leaderboards.countries[id];
      if (country) return country;
    }
    if (ranking && parent.matches('.违')) {
      const date = /^(\d{1,2}) ([A-Z][a-z]{2}) (\d{2}|\d{4})$/.exec(text);
      if (date && monthNumber.has(date[2])) {
        const year = date[3].length === 2 ? `20${date[3]}` : date[3];
        return `${year}/${monthNumber.get(date[2])}/${date[1]}`;
      }
    }
    if (section === 'competitions') {
      if (parent.matches('.孺 .壂')) {
        const days = /^1 day (\d+) h left$/.exec(text);
        if (days) return '剩余 1 天 ' + days[1] + ' 小时';
        const clock = /^(?:(\d+) h )?(\d+) min left$/.exec(text);
        if (clock) return '剩余 ' + (clock[1] ? clock[1] + ' 小时 ' : '') + clock[2] + ' 分钟';
        const remaining = /^(\d+) (day|days|hour|hours|minute|minutes) left$/.exec(text);
        if (remaining) {
          const unit = remaining[2].startsWith('day') ? '天' : remaining[2].startsWith('hour') ? '小时' : '分钟';
          return `剩余 ${remaining[1]} ${unit}`;
        }
        const entered = /^([\d,]+) entered$/.exec(text);
        if (entered) return `${entered[1]} 人参赛`;
      }
      if (parent.matches('.合.吃 .可')) {
        const ended = /^Ended ([A-Z][a-z]{2}) (\d{1,2}), (\d{4})$/.exec(text);
        if (ended && monthNumber.has(ended[1])) return `已于 ${ended[3]} 年 ${monthNumber.get(ended[1])} 月 ${ended[2]} 日结束`;
      }
      if (parent.matches('.瑸 .瑐, .瑵 span') && text.endsWith(' (all cars)')) {
        return text.slice(0, -' (all cars)'.length) + '（全部赛车）';
      }
    }
    if ((section === 'profile' || section === 'leaderboards') && parent.matches('.鴉')) {
      const comparison = /^Beats ([\d.]+)% of the field on average, over (\d+) boards?$/.exec(text);
      if (comparison) return `在 ${comparison[2]} 个榜单中平均超越 ${comparison[1]}% 的车手`;
      const finish = /^Your usual finish over the last (\d+) · best P(\d+)$/.exec(text);
      if (finish) return `最近 ${finish[1]} 场的常见名次 · 最佳第 ${finish[2]} 名`;
    }
    if (section === 'profile' && parent.matches('.鴤 .鴵')) {
      const percentile = /^Top ([\d.]+)%$/.exec(text);
      if (percentile) return `前 ${percentile[1]}%`;
    }
    if (section === 'profile' && parent.matches('.謄 .謎')) {
      const stats = /^([\d,.]+) km · ([\d,]+) races? · ([\d,]+) podiums?$/.exec(text);
      if (stats) return `${stats[1]} 公里 · ${stats[2]} 场比赛 · ${stats[3]} 次登台`;
    }
    if (section === 'gameOptions' && parent.matches('.姅 .嫝')) {
      const device = /^Keyboard \((\d+)\)$/.exec(text);
      if (device) return `键盘（${device[1]}）`;
    }
    if (section === 'news' && parent.matches('.辸 .辉')) {
      const sale = /^Sale ends (\d{1,2}) ([A-Z][a-z]+)$/.exec(text);
      const month = sale && monthNumber.get(sale[2].slice(0, 3));
      if (month) return `优惠截至 ${month} 月 ${sale[1]} 日`;
      const normalized = textKey(text.replace(/\s+/g, ' '));
      return config.news.text[normalized] ?? config.store.text[normalized] ?? null;
    }
    return null;
  }

  function sectionForPage() {
    if (location.origin !== 'https://game.raceroomracing.com') return null;
    const path = location.pathname.replace(/\/$/, '');
    if (homeRoutes.has(path)) return 'home';
    if (/^\/ranked(?:\/[^/]+){0,3}$/.test(path) || path === '/game/menu/launcher/multiplayer') return 'ranked';
    if (/^\/game\/menu\/launcher\/(?:single-race|championship|track-day|leaderboard-challenge|test-cars|competition)(?:\/[\w-]+){0,2}$/.test(path)) return 'drive';
    if (rankingRoutes.has(path)) return 'leaderboards';
    if (path === '/news') return 'news';
    if (path === '/user-settings') return 'settings';
    if (path === '/game-menu/replays') return 'replays';
    if (path === '/game-menu/replay-hud' || path === '/game-menu/race-monitor') return 'replayHud';
    if (path === '/game-menu/garage') return 'garage';
    if (path === '/game-menu/garage/pitstopPreset') return 'pitStopPresets';
    if (path === '/game-menu/car-setup') return 'carSetup';
    if (/^\/game-menu\/options(?:\/[\w-]+){0,2}$/.test(path)) return 'gameOptions';
    if (/^\/users\/[^/]+(?:\/(?:races|statistics|achievements|leaderboards|follows))?$/.test(path)) return 'profile';
    if (competitionRoutes.test(path)) return 'competitions';
    if (storeRoutes.test(path)) return 'store';
    return null;
  }

  function restore() {
    for (const [node, { source, target }] of translatedText) {
      if (node.data === target) node.data = source;
    }
    for (const [element, attributes] of translatedAttributes) {
      for (const [name, { source, target }] of attributes) {
        if (element.getAttribute(name) === target) element.setAttribute(name, source);
      }
    }
    translatedText.clear();
    translatedAttributes.clear();
    for (const [input, {source, target}] of tyreValues) {
      if (input.value === target) input.value = source;
    }
    tyreValues.clear();
  }

  function originalText(node) {
    const previous = translatedText.get(node);
    return previous?.target === node.data ? previous.source : node.data;
  }

  function profileTranslations(page) {
    const result = new Map();
    const read = element => {
      const node = element?.firstChild;
      return node?.nodeType === Node.TEXT_NODE ? node : null;
    };
    const path = location.pathname.replace(/\/$/, '');
    if (path.endsWith('/achievements')) {
      for (const card of document.querySelectorAll('.誓 > .麺')) {
        const title = read(card.querySelector('.楲 .嫝'));
        const description = read(card.querySelector('.楢'));
        const status = read(card.querySelector('.楟'));
        if (title) {
          const text = originalText(title).trim();
          const entry = page.achievements[textKey(text)];
          if (entry) {
            result.set(title, entry[0]);
            if (description) result.set(description, entry[1]);
          } else {
            const hidden = matchLabel(text, /^(?<count>\d+)(?<words>.+)$/, {
              words: ['15310c011f6b529d', 'd6d7a912b8b8a329'],
            });
            if (hidden) result.set(title, `还有 ${hidden.count} 项隐藏成就`);
          }
        }
        if (status) {
          const date = matchLabel(originalText(status).trim(),
            /^(?<words>.{7})(?<day>\d{1,2})\.(?<month>\d{1,2})\.(?<year>\d{4})$/,
            { words: 'e4bc9a52e91703b6' });
          if (date) result.set(status, `已获得 · ${date.year}年${Number(date.month)}月${Number(date.day)}日`);
        }
      }
    } else if (/^\/users\/[^/]+$/.test(path)) {
      for (const card of document.querySelectorAll('.鴊.鴤')) {
        const title = read(card.querySelector('.鴝'));
        if (!title) continue;
        const entry = page.achievements[textKey(originalText(title).trim())];
        if (!entry) continue;
        result.set(title, entry[0]);
        const description = read(card.querySelector('.鴉'));
        if (description) result.set(description, entry[1]);
        const unit = read(card.querySelector('.鴋'));
        const value = [...(card.querySelector('.鴵')?.childNodes ?? [])]
          .find(node => node.nodeType === Node.TEXT_NODE && /^[\d,.]+$/.test(originalText(node).trim()));
        if (unit && value && originalText(unit).trim() === 'to go' && entry[2]) {
          result.set(value, `还差 ${originalText(value).trim()}`);
          result.set(unit, entry[2]);
        }
      }
      for (const term of document.querySelectorAll('.謫 dl.麖 > dt')) {
        const label = read(term);
        if (!label || textKey(originalText(label).trim()) !== '04f4fe714dc35af9') continue;
        const value = read(term.nextElementSibling);
        if (!value) continue;
        const country = page.countries[textKey(originalText(value).trim())];
        if (country) result.set(value, country);
      }
    }
    return result;
  }

  function wizardTranslation(parent, text, id, wizard, common) {
    if (!parent.closest(wizard.selectors)) return null;
    if (parent.closest('.奴')) {
      return id === '64cf0efdcadbff8b' ? wizard.text[id] : null;
    }
    if (Object.hasOwn(wizard.text, id)) return wizard.text[id];
    if (Object.hasOwn(common, id)) return common[id];

    const step = matchLabel(text,
      /^(?<start>.{5})(?<step>\d+)(?<middle>.{4})(?<total>\d+)$/,
      { start: '876b129da0ede95c', middle: '8f7412e63d7eed65' });
    if (step) return `第 ${step.step} 步，共 ${step.total} 步`;
    const sweep = matchLabel(text,
      /^(?<start>.{11})(?<min>[-−]?\d+)°(?<middle>.{4})\+(?<max>\d+)°\.$/,
      { start: '0d27cd1e94809239', middle: '1e65b5ce22086e6e' });
    if (sweep) return `检测到的转动范围为 ${sweep.min}° 至 +${sweep.max}°。`;
    const gears = matchLabel(text, /^(?<count>\d+)(?<words>.+)$/, { words: '4106e86245e510c9' });
    if (gears) return `已检测到 ${gears.count} 个挡位。`;
    const devices = matchLabel(text, /^(?<words>.{26})(?<names>.+)$/,
      { words: '26ba399b1169cee3' });
    if (devices) return `此配置适用于 ${devices.names}`;
    const pedals = matchLabel(text, /^(?<names>.+)(?<words>.{149})$/,
      { words: 'ee775517c7a7d229' });
    if (pedals) {
      const names = pedals.names.split(', ').map(name => common[textKey(name)] ?? name);
      return `${names.join('、')}未达到最大行程。请在踏板软件中设置最大行程，或在「方向盘与踏板」中增大上限死区。`;
    }
    return null;
  }

  function driveTranslation(parent, text, dictionary) {
    if (parent.matches('.皱 span')) return storeCardTranslation(parent, text, config.store) ?? text;
    if (parent.matches('.樯')) {
      return text.split(' · ').map(part => {
        const mass = /^([\d.,]+)\s*kg with driver$/i.exec(part);
        if (mass) return mass[1] + ' 公斤（含车手）';
        const power = /^([\d.,]+)\s*hp$/i.exec(part);
        if (power) return power[1] + ' 马力';
        return ({ RWD: '后轮驱动', FWD: '前轮驱动', AWD: '全轮驱动', '4WD': '四轮驱动' })[part.toUpperCase()] ?? part;
      }).join(' · ');
    }
    if (parent.matches('.皆 dl dd')) {
      return text.split(' · ').map(part => {
        const grade = /^FIA grade (\d\w?)$/i.exec(part);
        if (grade) return 'FIA ' + grade[1] + ' 级';
        const more = /^(.+) and (\d+) more$/.exec(part);
        if (more) return more[1] + '，另有 ' + more[2] + ' 项赛事';
        return config.drive.trackDetails[textKey(part.toLowerCase())] ??
          config.store.text[textKey(part)] ?? part.replace(/ and more$/, ' 等');
      }).join(' · ');
    }
    if (parent.matches('.譋')) {
      const parts = text.split(' · ');
      if (parts.length > 1 && parts.some(part => /^\d+ layouts?$/i.test(part))) {
        const id = textKey(parts[0]);
        parts[0] = config.store.countries[id] ?? config.leaderboards.countries[id] ?? parts[0];
        text = parts.join(' · ').replace(/\b(\d+) layouts?\b/gi, '$1 种布局');
      }
    }
    if (parent.matches('header.铇 .铄')) {
      const [mode, ...rest] = text.split(' · ');
      const translated = dictionary[textKey(mode)];
      if (rest.length && translated !== undefined) return [translated, ...rest].join(' · ');
    }
    if (parent.matches('.熽, .謈 span, .途 .逘, .熌, .熃, .疹 .嫝, .疑, .瓬, .铉, .譋, .樍, .皼 .壂')) {
      for (const [before, after, render] of driveCounts) text = replaceCount(text, before, after, render);
      if (textKey(text.slice(-20)) === '340cb9992d9c0447') {
        text = `${text.slice(0, -20)} · 与我同组`;
      }
      const custom = matchLabel(text, /^(?<word>.{6})(?= · )/, { word: '9525b78e3a2eed8b' });
      if (custom) text = `自定义${text.slice(custom.word.length)}`;
      if (textKey(text) === '3278295943528178') text = '正午 · 随机';
      const phase = /^(.+?)(?= - \d+)/.exec(text);
      if (phase) {
        const id = textKey(phase[1]);
        if (drivePhases.has(id)) text = `${dictionary[id]}${text.slice(phase[1].length)}`;
      }
    }
    return text;
  }

  function carSetupTranslation(parent, text, page) {
    if (parent.matches('.麺.儹 .儅 > p')) {
      // The existing help pack contains only FNV-1a keys over code points.
      // Keep its original whitespace normalization and key algorithm.
      let hash = 2166136261;
      for (const char of text.replace(/\s+/g, ' ')) {
        hash = Math.imul(hash ^ char.codePointAt(0), 16777619);
      }
      return page.help[(hash >>> 0).toString(16)] ?? null;
    }
    if (parent.matches('.洤 .洱 .嫝, .麺.儹 > .儓, .儑') || parent.closest('[data-setting] .浞')) {
      const gear = matchLabel(text, /^(?<number>\d+)(?<ordinal>.{2})(?<label>.+)$/, {
        ordinal: ['4b522242fe11fb15', '593661cf0e87a0d4', '595476e39ea238bf', '414546916a4bcdcf'], label: '8a8665508dadcbb9',
      });
      if (gear) return `${gear.number} 挡`;
      const setting = /^(.+) (#?\d+)$/.exec(text);
      if (setting) {
        const id = textKey(setting[1]);
        if (setupNumbers.has(id)) return `${page.text[id]} ${setting[2]}`;
      }
    }
    if (parent.matches('.禵 .嫝')) {
      const range = /^(.+?):\s*([\d.]+°)$/.exec(text);
      if (range) {
        const id = textKey(range[1]);
        if (steeringRanges.has(id)) return `${page.text[id]}：${range[2]}`;
      }
    }
    if (parent.closest('.儠')) {
      const current = matchLabel(text, /^(?<words>.{15})"(?<name>.*)"$/, { words: '666e7a39dd527002' });
      if (current) return `当前调校：「${current.name}」`;
      const unsaved = matchLabel(text, /^(?<name>.+)(?<words>.{20})$/,
        { words: '4efc106e14e6226d' });
      if (unsaved) return `「${unsaved.name}」有未保存的改动`;
    }
    if (parent.closest('.鴠')) {
      const lap = matchLabel(text, /^(?<head>.{5})(?<number>\d+) (?<time>\(.+\))(?<tail>.*)$/,
        { head: '9298ae8778bea657' });
      if (lap) {
        const fastest = textKey(lap.tail.slice(-11)) === '33ecc4242bdb78a4';
        const tail = fastest ? `${lap.tail.slice(0, -11)}最快圈速` : lap.tail;
        return `第 ${lap.number} 圈 ${lap.time}${tail}`;
      }
      const pressure = matchLabel(text, /^(?<words>.{10})(?<amount>[\d.]+)$/,
        { words: 'f1dd8f58d5283d81' });
      if (pressure) return `胎压：${pressure.amount}`;
    }
    return null;
  }

  const storeMonths = ['January', 'February', 'March', 'April', 'May', 'June',
    'July', 'August', 'September', 'October', 'November', 'December'];

  function storeDate(value) {
    const parts = /^(\d{1,2}) ([A-Za-z]+)$/.exec(value);
    if (!parts) return value;
    const month = storeMonths.indexOf(parts[2]) + 1;
    return month ? `${month}月${Number(parts[1])}日` : value;
  }

  function storeTranslation(text, dictionary) {
    const price = matchLabel(text, /^(?<label>.+?) (?<amount>\p{Sc}\s*\d[\d.,\s]*|\d[\d.,\s]*\s*(?:\p{Sc}|[A-Z]{3}))$/u,
      { label: ['c35b0729f2901714', 'a40140721ecc8bcd'] });
    if (price) return textKey(price.label) === 'c35b0729f2901714'
      ? `支付 ${price.amount}` : `以 ${price.amount} 购买通行证`;
    const credits = matchLabel(text, /^(?<label>\S+) (?<amount>\d[\d.,\s]*) (?<unit>\S+)$/,
      { label: '555cbe6879fe4870', unit: 'fd2fa8a38f7f3798' });
    if (credits) return `保留 ${credits.amount} VRP`;
    const days = matchLabel(text, /^(?:(?<label>.+?) )?(?<days>\d+) (?<unit>\S+)$/,
      { unit: ['e44f21fd765dba8c', 'f691d28a64a0eeb7'] });
    if (days) {
      if (!days.label) return `${days.days} 天`;
      if (['7ecf90df29804d63', '2a3c99d352aa39ed'].includes(textKey(days.label))) return `畅玩全部内容 ${days.days} 天`;
    }
    const day = matchLabel(text, /^(?<label>.+?) (?<day>\d+)$/, { label: 'cb0f057a7a89fd35' });
    if (day) return `第 ${day.day} 天`;
    const ends = matchLabel(text, /^(?<label>.+?) (?<days>\d+) (?<unit>\S+) (?<after>.+?) \((?<date>[^()]+)\)$/,
      { label: 'ed4b4ad310d20d56', unit: ['e44f21fd765dba8c', 'f691d28a64a0eeb7'], after: 'ced96df3aff20a4c' });
    if (ends) return `此通行证将在激活 ${ends.days} 天后到期（${storeDate(ends.date)}）`;
    const date = matchLabel(text, /^(?<label>.+?) (?<date>\d{1,2} [A-Za-z]+)$/,
      { label: ['ae5379d507f744fb', '437c2f3c6523c18c'] });
    if (date) return `${textKey(date.label) === 'ae5379d507f744fb' ? '有效期至' : '促销截止'} ${storeDate(date.date)}`;
    const items = matchLabel(text, /^(?<cars>\d+) (?<carWord>\S+) (?<join>\S+) (?<count>\d+) (?<itemWord>\S+)(?: (?<forWord>\S+) (?<days>\d+) (?<unit>\S+))?$/,
      { carWord: ['95276dd65e163909', '047458e169697274'], join: ['41387a9e4d5fa44b', '0f29c2a66beda11e'] });
    if (items) {
      const type = textKey(items.itemWord);
      if (textKey(items.join) === '41387a9e4d5fa44b' && !items.days &&
          ['702da6a79f7632f0', 'ab3e0bffe45c07dd'].includes(type)) return `${items.cars} 辆赛车 · ${items.count} 个组别`;
      if (textKey(items.join) === '0f29c2a66beda11e' && ['50b1805d2f54d981', '7b3d6c3c34355b73'].includes(type)) {
        const content = `${items.cars} 辆赛车和 ${items.count} 条赛道`;
        if (!items.days) return content;
        if (textKey(items.forWord) === 'acf38390c100b3d3' && ['e44f21fd765dba8c', 'f691d28a64a0eeb7'].includes(textKey(items.unit))) {
          return `${content}，畅玩 ${items.days} 天`;
        }
      }
    }
    const owned = matchLabel(text, /^(?<owned>\d+) (?<of>\S+) (?<total>\d+) (?<label>\S+)$/,
      { of: '69343c6802bf0823', label: 'e367307e4b93008b' });
    if (owned) return `已拥有 ${owned.owned} / ${owned.total}`;
    const tab = /^(?<label>\S+) · (?<count>\d+)$/.exec(text)?.groups;
    if (tab && ['15554cf64ec0aeb0', '96c4fa7dcb675feb'].includes(textKey(tab.label))) {
      return `${dictionary[textKey(tab.label)]} · ${tab.count}`;
    }
    return null;
  }

  function storeCardTranslation(parent, text, page) {
    if (parent.matches('.譋')) {
      const versions = matchLabel(text, /^(?<count>[0-9]+) (?<unit>\S+)(?: · (?<price>.+))?$/,
        { unit: ['4671ae9768c27e33', 'c8f650ec9da9c668'] });
      if (versions) {
        const price = textKey(versions.price ?? '') === '1c5c36fbef82fa65' ? '免费' : versions.price;
        return `${versions.count} 个版本${price ? ` · ${price}` : ''}`;
      }
      const free = matchLabel(text, /^(?<name>.+) · (?<label>\S+)$/, { label: '1c5c36fbef82fa65' });
      if (free) return `${free.name} · 免费`;
    }
    if (parent.closest('.譵')) {
      const grid = matchLabel(text, /^(?<head>.{13}) (?<name>.+) (?<tail>\S+)$/,
        { head: '65827ae144cf5981', tail: 'af871a91e2ba7871' });
      if (grid) return `补齐你的 ${grid.name} 赛车阵容`;
    }
    if (parent.matches('.閲, .豷')) {
      const counts = matchLabel(text, /^(?<count>[0-9]+) (?<unit>\S+)$/,
        { unit: ['6192a8ba805d8f10', 'f89309caa6648434', 'cac17cff2f19c989', 'ba9710644aaae7ef'] });
      if (counts) return `${counts.count} ${parent.matches('.閲') ? '款涂装' : '种布局'}`;
    }
    if (parent.matches('dl dd')) {
      const engine = /^(?:(?:(?<size>\d+(?:[.,]\d+)?)L )?(?<shape>Inline-|Boxer-|V)(?<cyl>\d+)|Electric motor) · (?<mount>\S+)$/.exec(text)?.groups;
      if (engine) {
        const mounts = { '556816998d7e3c6d': '前置', '9d6b6dec3639b0a8': '中置', c76708fa9b03d1d6: '后置' };
        const mount = mounts[textKey(engine.mount)];
        if (mount) {
          if (!engine.shape) return `电动机 · ${mount}`;
          const shape = { 'Inline-': '直列', 'Boxer-': '水平对置', V: 'V 型' }[engine.shape];
          const size = engine.size ? `${engine.size} 升 ` : '';
          return `${size}${shape} ${engine.cyl} 缸 · ${mount}`;
        }
      }
      const more = matchLabel(text, /^(?<names>.+) (?<join>\S+) (?<count>[0-9]+) (?<tail>\S+)$/,
        { join: '0f29c2a66beda11e', tail: 'e85541e0e515c7be' });
      if (more) return `${more.names}，另有 ${more.count} 项`;
      const type = matchLabel(text, /^(?<name>.+) · (?<era>\S+)$/,
        { name: ['09a2151ee0ef44ef', 'ecdb8efc2edaf2fa', '475260f52a65f474', 'a60721eb64aeee4f', 'c819c67574717ac1'],
          era: 'ccd7ab041e61129f' });
      if (type) return `${page.text[textKey(type.name)]} · ${page.text[textKey(type.era)]}`;
    }
    if (parent.matches('span:not([class]), .铻 > .铉')) {
      const place = /^(?<city>.+), (?<country>[^,]+)$/.exec(text)?.groups;
      const id = textKey(place?.country ?? text);
      const country = page.countries[id] ?? config.leaderboards.countries[id];
      if (country) return place ? `${place.city}，${country}` : country;
    }
    return null;
  }

  function translate(root, collectLabels) {
    const section = sectionForPage();
    if (section !== lastSection) restore();
    lastSection = section;
    const visible = [];
    if (!section || !document.body) return { active: Boolean(section), labels: [] };

    const page = config[section];
    if (section === 'carSetup') {
      // The stepper renders the compound in a read-only input and a width-measuring span.
      for (const input of document.querySelectorAll('[data-setting^="TyreCompound"] input[data-stepper-input][readonly]')) {
        const previous = tyreValues.get(input);
        const source = previous?.target === input.value ? previous.source : input.value;
        const target = page.tyres[textKey(source)];
        if (target) {
          if (input.value !== target) input.value = target;
          tyreValues.set(input, {source, target});
        } else tyreValues.delete(input);
      }
      for (const input of tyreValues.keys()) if (!input.isConnected) tyreValues.delete(input);
    }
    const legacy = section === 'replays' || section === 'gameOptions' || section === 'garage' ||
      section === 'carSetup' || section === 'pitStopPresets' || section === 'replayHud';
    const scopedText = Object.entries(page.scopedText ?? {});
    if (section === 'garage') scopedText.push(...Object.entries(config.replayHud.scopedText));
    const wizard = section === 'gameOptions' && /^\/game-menu\/options\/controls\/wizard\/?$/.test(location.pathname)
      ? config.controlWizard : null;
    const profileText = section === 'profile' ? profileTranslations(page) : null;
    const walker = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    const foundText = new Map();
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const source = originalText(node);
      const text = source.trim();
      const parent = node.parentElement;
      if (!parent || parent.closest(excluded)) continue;
      const id = textKey(text);
      let chinese = wizard ? wizardTranslation(parent, text, id, wizard, page.text) : profileText?.get(node);
      for (const [selector, dictionary] of scopedText) {
        if (chinese) break;
        if (Object.hasOwn(dictionary, id) && parent.closest(selector)) chinese = dictionary[id];
      }
      if (!chinese) {
        const dictionary = !legacy && parent.closest(nav) ? config.nav : page.text;
        if ((dictionary === config.nav || (page.selectors && parent.closest(page.selectors))) &&
            Object.hasOwn(dictionary, id)) {
          chinese = dictionary[id];
        } else if (!legacy && Object.hasOwn(config.toolbar.text, id) && parent.closest(config.toolbar.selectors)) {
          chinese = config.toolbar.text[id];
        }
      }
      if (!chinese && !legacy && parent.matches('dialog.倬 .杄')) {
        const car = matchLabel(text, /^(?<type>\S+) · (?<verb>\S+) (?<count>[0-9]+) (?<unit>\S+)$/,
          { type: '66fef0810b9e2e1a', verb: 'cfdb2d7c0a10f54e', unit: ['6192a8ba805d8f10', 'f89309caa6648434'] });
        if (car) chinese = `赛车 · 含 ${car.count} 款涂装`;
      }
      if (!chinese && section === 'gameOptions') {
        const usable = parent.matches('.淟') && matchLabel(text, /^(?<value>\d+(?:\.\d+)?)%(?<word>.+)$/,
          { word: 'a87032334519dc84' });
        const above = parent.matches('.闕') && matchLabel(text, /^(?<value>\d+(?:\.\d+)?)%(?<word>.+)$/,
          { word: 'f91278a4a3dabd43' });
        const band = parent.matches('.闕') && matchLabel(text, /^(?<min>\d+) - (?<max>\d+)(?<word>.+)$/,
          { word: '0d9ace6464365052' });
        const matches = parent.closest('label.玐') && matchLabel(text, /^(?<count>\d+)(?<word>.+)$/,
          { word: ['e265e348b5b9c21c', '93649fd75d6ea9ee', 'ab674f2c52a6e921'] });
        if (matches) chinese = `${matches.count} 项结果`;
        if (usable) chinese = `可用行程 ${usable.value}%`;
        if (above) chinese = `以上车速为 ${above.value}%`;
        if (band) chinese = `${band.min}–${band.max} 公里/小时`;
      }
      if (!chinese && section === 'garage') {
        const percentile = parent.matches('.鱨') && matchLabel(text,
          /^(?<word>.{4})(?<value>\d+(?:\.\d+)?)%$/, { word: '1bb795b4aa6517ae' });
        if (percentile) chinese = `前 ${percentile.value}%`;
        const lapRace = parent.matches('.崛') && /^(\d+) laps?(?:[,，]\s*(.+))?$/i.exec(text);
        if (lapRace) chinese = `${lapRace[1]} 圈${lapRace[2] ? '，' + (page.text[textKey(lapRace[2])] ?? lapRace[2]) : ''}`;
        const duration = !lapRace && parent.matches('.崃 .崛') && /^(?:(.+?)[,，]\s*)?(\d+(?:\.\d+)?)\s+([a-z]+)$/i.exec(text);
        if (duration) {
          const [, prefix, amount, unit] = duration;
          const translated = durationUnits[textKey(unit.toLowerCase())];
          if (translated) chinese = `${prefix ? `${prefix}，` : ''}${amount} ${translated}`;
        }
        const wind = parent.matches('.崅 dl.麖 > dd') && matchLabel(text,
          /^(?<value>\d+(?:\.\d+)?)\s*(?<unit>\S+)\s+(?<direction>\S+)$/, { unit: 'd53c31f29334d415' });
        if (wind) {
          const direction = windDirections[textKey(wind.direction)];
          if (direction) chinese = `${wind.value} 米/秒 · ${direction}`;
        }
      }
      if (!chinese && section === 'carSetup') {
        if (parent.matches('[data-setting^="TyreCompound"] .浮')) chinese = page.tyres[id];
        if (!chinese) chinese = carSetupTranslation(parent, text, page);
      }
      if (!chinese && section === 'store') {
        if (parent.closest(page.selectors)) {
          chinese = page.text[textKey(text.replace(/\s+/g, ' '))];
        }
        if (!chinese && parent.closest('.焧, .呕, .徹, .徸, .辜')) {
          chinese = storeTranslation(text, page.text);
        }
        if (!chinese) chinese = storeCardTranslation(parent, text, page);
      }
      if (!chinese && section === 'replayHud' && parent.matches('.蘴 .蘽')) {
        const lap = matchLabel(text, /^(?<word>\S+)\s+(?<count>\d+)$/, { word: 'b6eb148a8b3a1b37' });
        if (lap) chinese = `第 ${lap.count} 圈`;
      }
      if (!chinese && section === 'drive') {
        const translated = driveTranslation(parent, text, page.text);
        if (translated !== text) chinese = translated;
      }
      if (!chinese) chinese = translateMenuDetails(section, parent, text, id);
      if (!chinese) continue;
      const target = source.replace(text, () => chinese);
      foundText.set(node, { source, target });
      if (node.data !== target) node.data = target;
      if (collectLabels) visible.push([parent, chinese]);
    }
    for (const [node, { source, target }] of translatedText) {
      if (foundText.has(node) || (node.isConnected && !root.contains(node))) continue;
      if (node.data === target) node.data = source;
      translatedText.delete(node);
    }
    for (const item of foundText) translatedText.set(...item);

    const toolbarAttributes = config.toolbar.attributes ?? {};
    const pageAttributes = page.attributes ?? {};
    for (const name of new Set([...Object.keys(toolbarAttributes), ...Object.keys(pageAttributes)])) {
      const elements = root.querySelectorAll(`[${name}]`);
      for (const element of root.hasAttribute(name) ? [root, ...elements] : elements) {
        const attributes = translatedAttributes.get(element) ?? new Map();
        const current = element.getAttribute(name);
        const previous = attributes.get(name);
        const source = previous?.target === current ? previous.source : current;
        const local = pageAttributes[name] ?? {};
        const shared = toolbarAttributes[name] ?? {};
        const id = textKey(source);
        let target = Object.hasOwn(local, id) ? local[id] :
          element.closest(config.toolbar.selectors) ? shared[id] : null;
        if (!target && section === 'store' && name === 'aria-label' && element.matches('button, [role=button]')) {
          const pageNumber = matchLabel(source, /^(?<index>[0-9]+) (?<of>\S+) (?<total>[0-9]+)$/,
            { of: '69343c6802bf0823' });
          if (pageNumber) target = `第 ${pageNumber.index} 项，共 ${pageNumber.total} 项`;
        }
        if (!target) {
          if (previous?.target === current) element.setAttribute(name, source);
          attributes.delete(name);
          continue;
        }
        if (current !== target) element.setAttribute(name, target);
        attributes.set(name, { source, target });
        translatedAttributes.set(element, attributes);
      }
    }
    for (const [element, attributes] of translatedAttributes) {
      for (const name of attributes.keys()) {
        if (!element.hasAttribute(name)) attributes.delete(name);
      }
      if (!element.isConnected || !attributes.size) translatedAttributes.delete(element);
    }
    // Batch layout reads after all writes. Only manual refresh and the initial
    // injection need visible labels for the diagnostic result.
    const labels = new Set();
    for (const [parent, text] of visible) if (parent.getClientRects().length) labels.add(text);
    return { active: true, section, labels: [...labels] };
  }

  let dirtyRoot;
  let lastPath;
  function refresh(collectLabels = true) {
    const section = sectionForPage();
    // Profile and setup labels depend on other cards and read-only input values.
    const full = collectLabels || lastPath !== location.pathname || section === 'profile' ||
      section === 'carSetup' || !dirtyRoot?.isConnected || !document.body?.contains(dirtyRoot);
    const root = full ? document.body : dirtyRoot;
    dirtyRoot = null;
    lastPath = location.pathname;
    try { return translate(root, collectLabels); }
    finally { observer.takeRecords(); } // Discard only our own synchronous writes.
  }

  function schedule(records) {
    if (stopped) return;
    if (!Array.isArray(records)) dirtyRoot = document.body;
    else for (const {target} of records) {
      if (dirtyRoot === document.body) break;
      const element = target.nodeType === Node.ELEMENT_NODE ? target : target.parentElement;
      if (!element?.isConnected) { dirtyRoot = document.body; break; }
      if (!dirtyRoot) dirtyRoot = element;
      while (dirtyRoot && !dirtyRoot.contains(element)) dirtyRoot = dirtyRoot.parentElement;
      if (!dirtyRoot) dirtyRoot = document.body;
    }
    if (queued) return;
    queued = true;
    requestAnimationFrame(() => {
      queued = false;
      if (!stopped) refresh(false);
    });
  }

  if (!sectionForPage()) return { active: false, labels: [] };
  globalThis[key]?.stop();
  const observer = new MutationObserver(schedule);
  observer.observe(document.documentElement, {
    subtree: true, childList: true, characterData: true, attributes: true,
    attributeFilter: ['placeholder', 'title', 'aria-label'],
  });
  globalThis.navigation?.addEventListener('navigatesuccess', schedule);
  globalThis[key] = {
    refresh,
    stop() {
      stopped = true;
      observer.disconnect();
      globalThis.navigation?.removeEventListener('navigatesuccess', schedule);
      restore();
      delete globalThis[key];
    },
  };
  return refresh();
})
