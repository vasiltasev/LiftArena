// Phase 5 (Polish) screen mockups, issue #203.
// Usage (from the repo root): node design/mockups/p5.mjs design/mockups/mockups-p5.html
// Builds on the helpers and tokens in gen.mjs, p1.mjs and p2.mjs.
import { writeFileSync } from 'node:fs';
import { L, P, icon, badge, btn, avatar, qr, GYMS, board, page, money } from './gen.mjs';
import { seg, ms, web, tbl, chip, extraCss } from './p1.mjs';
import { p2Css } from './p2.mjs';

Object.assign(P, {
  play: '<polygon points="6 3 20 12 6 21 6 3"/>',
  swap: '<path d="m16 3 4 4-4 4"/><path d="M20 7H4"/><path d="m8 21-4-4 4-4"/><path d="M4 17h16"/>',
  laptop: '<path d="M20 16V7a2 2 0 0 0-2-2H6a2 2 0 0 0-2 2v9m16 0H4m16 0 1.28 2.55a1 1 0 0 1-.9 1.45H3.62a1 1 0 0 1-.9-1.45L4 16"/>',
});

const n = (en, mk) => L(en, mk);
const roles = () => [
  ['building', n('Owner', 'Сопственик'), n('Dashboard, offers, analytics', 'Табла, понуди, аналитика')],
  ['scan', n('Front desk', 'Рецепција'), n('Check-ins, till, cash drawer', 'Пријави, каса, продажба')],
  ['dumbbell', n('Trainer', 'Тренер'), n('Today, my members, workouts', 'Денес, мои членови, тренинзи')],
  ['user', n('Member', 'Член'), n('Book, check in, track workouts', 'Резервирај, пријави се, тренинзи')],
];

// The demo is labelled everywhere: a visitor must never mistake it for a real gym's data.
const demoBar = (short = false) => `<div class="demo-bar row between">${badge('info', n('Demo', 'Демо'))}<span class="caption grow">${short ? n('Sample gym, reset nightly', 'Примерна теретана') : n('Sample data, reset every night. Nothing you do here is real.', 'Примерни податоци, се ресетираат секоја ноќ. Ништо тука не е вистинско.')}</span><span class="label link row g1">${icon('swap', 16)}${n('Switch role', 'Смени улога')}</span></div>`;

// ---------- mobile ----------
const mWelcomeDemo = () => ms(`<div class="col center g5 welcome"><span class="logo xl">LA</span><div class="col center g2"><div class="display center-t">LiftArena</div><div class="body-l secondary center-t">${n('Your gym in your pocket.', 'Вашата теретана во џеб.')}</div></div></div>
  <div class="col g3 bottom-stack"><div class="card g2"><div class="row g2">${icon('play', 18, 'link')}<span class="body-strong">${n('Try the demo', 'Пробај го демото')}</span></div><div class="caption muted">${n('Look around as a member or a trainer of a sample gym. No account needed.', 'Разгледајте како член или тренер на примерна теретана. Не треба профил.')}</div><div class="row g2">${btn('secondary', n('Member', 'Член'), 'grow')}${btn('secondary', n('Trainer', 'Тренер'), 'grow')}</div></div>
  ${btn('primary', n('Log in', 'Најава'), 'full')}${btn('ghost', n('Create an account', 'Креирај профил'), 'full')}</div>`, { cls: 'brand-lift' }); // no gym chosen yet: LiftArena's own brand

const mDemoHome = (g) => ms(`${demoBar(true)}<header class="row between"><div class="row g3"><span class="logo">${g.ini}</span><div><div class="h heading3">${g.name}</div><div class="caption muted">${n('Demo gym · Skopje', 'Демо теретана · Скопје')}</div></div></div><span class="iconbtn">${icon('bell', 22)}</span></header>
  <div class="card g2"><div class="overline muted">${n('Your membership', 'Вашата членарина')}</div><div class="heading3">${n('Monthly with trainer', 'Месечна со тренер')}</div><div class="caption muted">${n('Valid until 17 Jan · trainer Marko', 'Важи до 17 јан · тренер Марко')}</div></div>
  <div class="card g2"><div class="overline muted">${n('Next class', 'Следен час')}</div><div class="row between"><span class="body-strong">Spin · 18:00</span>${badge('success', n('Booked', 'Резервирано'))}</div></div>`, { tab: 0 });

const mSwitchRole = () => ms(`${demoBar(true)}<div class="h heading1">${n('Switch role', 'Смени улога')}</div><div class="caption muted">${n('The same sample gym, seen by someone else.', 'Истата примерна теретана, од друга улога.')}</div>
  <div class="list">${roles().filter((r, i) => i >= 2).map(([ic, t, d], i) => `<div class="lrow ${i === 1 ? 'lrow-on' : ''}"><span class="row-ic">${icon(ic, 20)}</span><div class="grow"><div class="body-strong">${t}</div><div class="caption muted">${d}</div></div>${i === 1 ? icon('check', 20, 'link') : ''}</div>`).join('')}</div>
  <div class="caption muted">${n('Owner and front desk work on the web dashboard.', 'Сопственикот и рецепцијата работат на веб-таблата.')}</div>`);

// ---------- web: demo entry ----------
const wLandingDemo = () => `<div class="screen web brand-lift land"><div class="land-nav row between"><div class="row g3"><span class="logo">LA</span><span class="heading3">LiftArena</span></div><div class="row g6"><span class="label secondary">${n('Features', 'Можности')}</span><span class="label secondary">${n('Pricing', 'Цени')}</span><span class="label secondary">${n('Log in', 'Најава')}</span>${btn('primary', n('Start free trial', 'Започни бесплатна проба'), 'sm')}</div></div>
  <div class="land-hero col g4"><span class="overline link">${n('Try it now: no sign-up', 'Пробајте сега: без регистрација')}</span><div class="land-h">${n('See LiftArena as each person in a gym', 'Видете ја LiftArena од секоја улога во теретана')}</div><div class="body-l secondary">${n('A sample gym with three months of members, classes, payments and workouts. Reset every night.', 'Примерна теретана со три месеци членови, часови, плаќања и тренинзи. Се ресетира секоја ноќ.')}</div></div>
  <div class="demo-roles">${roles().map(([ic, t, d]) => `<div class="card g2 demo-card"><span class="big-ic sm">${icon(ic, 28)}</span><div class="heading3">${t}</div><div class="caption muted">${d}</div>${btn('primary', n('Log in as ', 'Најави се како ') + t.toLowerCase(), 'full')}</div>`).join('')}</div>
  <div class="row g2 caption muted">${icon('phone', 16)}${n('The member and trainer apps: Android APK · iPhone via Expo Go (see README).', 'Апликацијата за членови и тренери: Android APK · iPhone преку Expo Go (види README).')}</div></div>`;

const wDemoDashboard = (g) => web(g, 0, n('Good morning, Ana', 'Добро утро, Ана'), `<div class="kpis">${[['148', n('Active members', 'Активни членови')], ['37', n('Check-ins today', 'Пријави денес')], [money(412300), n('Revenue this month', 'Приход овој месец')], ['4', n('Payments overdue', 'Задоцнети плаќања')]].map(([v, t]) => `<div class="card kpi"><div class="caption muted">${t}</div><div class="display">${v}</div></div>`).join('')}</div>`, { banner: demoBar() });

// ---------- web: member portal ----------
const portalNav = (g, active) => `<div class="portal-nav row between"><div class="row g3"><span class="logo">${g.ini}</span><span class="h heading3">${g.name}</span></div><nav class="row g5">${[n('Home', 'Почетна'), n('Schedule', 'Распоред'), n('Membership', 'Членарина'), n('Check-in', 'Пријава'), n('Workouts', 'Тренинзи'), n('Messages', 'Пораки')].map((t, i) => `<span class="label ${i === active ? 'portal-on' : 'secondary'}">${t}</span>`).join('')}</nav><div class="row g3"><span class="iconbtn">${icon('bell', 20)}</span>${avatar('AP', 32)}</div></div>`;
const portal = (g, active, body) => `<div class="screen web portal">${portalNav(g, active)}<div class="portal-body">${body}</div></div>`;

const pHome = (g) => portal(g, 0, `<div class="h heading1">${n('Hi, Ana', 'Здраво, Ана')}</div><div class="portal-grid">
  <div class="card g2"><div class="overline muted">${n('Your membership', 'Вашата членарина')}</div><div class="heading3">${n('Monthly with trainer', 'Месечна со тренер')}</div><div class="caption muted">${n('Renews 17 Jan · trainer Marko', 'Се обновува 17 јан · тренер Марко')}</div>${btn('secondary', n('Manage', 'Управувај'))}</div>
  <div class="card g2"><div class="overline muted">${n('Live now', 'Сега во салата')}</div><div class="row g2 base"><span class="display">~42</span><span class="body muted">${n('people in the gym', 'луѓе во салата')}</span></div><div class="bar"><span style="width:35%"></span></div></div>
  <div class="card g2"><div class="overline muted">${n('Coming up', 'Наскоро')}</div><div class="row between"><span class="body-strong">Spin · ${n('Today 18:00', 'Денес 18:00')}</span>${badge('success', n('Booked', 'Резервирано'))}</div><div class="row between"><span class="body-strong">${n('Personal training · Tue 07:00', 'Персонален · вто 07:00')}</span>${badge('info', n('Weekly', 'Неделно'))}</div></div>
  <div class="card g2"><div class="overline muted">${n('Last workout', 'Последен тренинг')}</div><div class="body-strong">${n('Chest & triceps · 16 sets', 'Гради и трицепс · 16 серии')}</div><div class="caption muted">${n('Bench press record: 72.5 kg', 'Рекорд бенч преса: 72,5 kg')}</div></div></div>`);

const pSchedule = (g) => portal(g, 1, `<div class="row between"><div class="h heading1">${n('Schedule', 'Распоред')}</div>${seg([n('Classes', 'Часови'), n('Appointments', 'Термини'), n('Facilities', 'Простории')], 0)}</div>
  <div class="row g2">${['Mon 15', 'Tue 16', 'Wed 17', 'Thu 18', 'Fri 19', 'Sat 20', 'Sun 21'].map((d, i) => chip(d, i === 3)).join('')}</div>
  <div class="card">${tbl([n('Time', 'Време'), n('Class', 'Час'), n('Trainer', 'Тренер'), n('Places', 'Места'), ''], [
    ['09:30', 'Pilates', n('Elena', 'Елена'), '6 / 12', btn('secondary', n('Book', 'Резервирај'), 'sm')],
    ['18:00', 'Spin', n('Marko', 'Марко'), n('Full', 'Полно'), badge('success', n('Booked', 'Резервирано'))],
    ['19:15', 'Crossfit', n('Marko', 'Марко'), n('Full · waitlist 2', 'Полно · чекаат 2'), btn('ghost', n('Join waitlist', 'Листа на чекање'), 'sm')],
  ])}</div>`);

const pMembership = (g) => portal(g, 2, `<div class="h heading1">${n('Membership', 'Членарина')}</div><div class="portal-grid">
  <div class="card g3"><div class="heading3">${n('Monthly with trainer', 'Месечна со тренер')}</div><div class="caption muted">${n('3.000 MKD / month · card · renews 17 Jan', '3.000 ден. / месец · картичка · се обновува 17 јан')}</div><div class="row g2">${btn('secondary', n('Freeze', 'Замрзни'))}${btn('secondary', n('Change card', 'Смени картичка'))}${btn('ghost', n('Cancel at period end', 'Откажи на крај на периодот'))}</div></div>
  <div class="card g2"><div class="heading3">${n('Buy more', 'Купи повеќе')}</div><div class="row between"><span class="body">${n('Sauna 10 visits', 'Сауна 10 посети')}</span>${btn('primary', '1.200 ' + n('MKD', 'ден.'), 'sm')}</div><div class="row between"><span class="body">${n('PT 12 sessions', 'ПТ 12 термини')}</span>${btn('primary', '9.000 ' + n('MKD', 'ден.'), 'sm')}</div></div></div>
  <div class="card">${tbl([n('Date', 'Датум'), n('What', 'Што'), n('Paid by', 'Плаќање'), n('Amount', 'Износ')], [['17.12', n('Monthly with trainer', 'Месечна со тренер'), n('Card', 'Картичка'), '3.000'], ['12.12', n('2 × Water 0.5 l (desk)', '2 × Вода 0,5 l (рецепција)'), n('Cash', 'Готовина'), '120']])}</div>`);

const pCheckIn = (g) => portal(g, 3, `<div class="col center g4 portal-qr"><div class="h heading1">${n('Check in', 'Пријава')}</div><div class="qr-card">${qr(220)}</div><div class="caption muted center-t">${n('Show this at the desk or the kiosk. It changes every 30 seconds, so a screenshot won\'t work.', 'Покажете го на рецепција или киоск. Се менува на секои 30 секунди, па слика од екран не работи.')}</div>${badge('info', n('Works best on your phone: the app keeps it offline', 'Најдобро на телефон: апликацијата работи и без интернет'))}</div>`);

const pWorkouts = (g) => portal(g, 4, `<div class="row between"><div class="h heading1">${n('Workouts', 'Тренинзи')}</div>${badge('neutral', n('Logging is in the app', 'Внесувањето е во апликацијата'))}</div><div class="portal-grid">
  <div class="card g2"><div class="heading3">${n('History', 'Историја')}</div>${[[n('Today', 'Денес'), n('Chest & triceps · 16 sets · with Marko', 'Гради и трицепс · 16 серии · со Марко')], [n('Mon 15 Dec', 'Пон 15 дек'), n('Legs · 14 sets · solo', 'Нозе · 14 серии · сам')]].map(([d, t]) => `<div class="row between topline"><span class="body-strong">${d}</span><span class="caption muted">${t}</span></div>`).join('')}</div>
  <div class="card g2"><div class="heading3">${n('Bench press', 'Бенч преса')}</div><div class="row g4"><div><div class="caption muted">${n('Heaviest', 'Најтешко')}</div><div class="heading2">72,5 kg</div></div><div><div class="caption muted">${n('Est. 1-rep max', 'Проц. 1 повт.')}</div><div class="heading2">80 kg</div></div></div><div class="spark"></div></div></div>`);

const pMessages = (g) => portal(g, 5, `<div class="h heading1">${n('Messages', 'Пораки')}</div><div class="portal-msg"><div class="card">${[[g.name + n(' · reception', ' · рецепција'), n('Yes, the sauna is open until 22:00.', 'Да, сауната работи до 22:00.'), 1], [n('Marko (trainer)', 'Марко (тренер)'), n('Great job today!', 'Одлично денес!'), 0]].map(([w, t, u]) => `<div class="row between topline"><div><div class="${u ? 'body-strong' : 'body'}">${w}</div><div class="caption muted">${t}</div></div>${u ? `<span class="count-pill">1</span>` : ''}</div>`).join('')}</div>
  <div class="card g3"><div class="bub">${n('Is the sauna open tonight?', 'Дали сауната работи вечерва?')}</div><div class="bub mine">${n('Yes, the sauna is open until 22:00.', 'Да, сауната работи до 22:00.')}</div><div class="row g2"><span class="field grow">${n('Write a message', 'Напишете порака')}</span>${btn('primary', n('Send', 'Испрати'))}</div></div></div>`);

const pNoMembership = (g) => portal(g, 0, `<div class="col center g4 welcome"><span class="big-ic">${icon('user', 40)}</span><div class="heading2">${n('No active membership', 'Нема активна членарина')}</div><div class="body secondary center-t">${n('Buy an offer here or at the desk. You can still sign the waiver and look at the schedule.', 'Купете понуда тука или на рецепција. Изјавата и распоредот се достапни и без членарина.')}</div>${btn('primary', n('See offers', 'Види понуди'))}</div>`);

// ---------- boards ----------
const mobile = [mWelcomeDemo, mDemoHome, mSwitchRole];
const webDemo = [wLandingDemo, wDemoDashboard];
const portalAll = [pHome, pSchedule, pMembership, pCheckIn, pWorkouts, pMessages, pNoMembership];

export const specs = [
  ['P5 · Mobile · Demo entry · Iron Peak · Light · English', 'Welcome with "Try the demo" · Home with the demo banner · Switch role', GYMS.iron, 'light', 'en', mobile],
  ['P5 · Mobile · Demo entry · Zen Flow · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.zen, 'dark', 'mk', mobile],
  ['P5 · Web · Demo entry · Light · English', 'Landing with "Log in as…" for each role · Dashboard with the demo banner', GYMS.zen, 'light', 'en', webDemo],
  ['P5 · Web · Demo entry · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', webDemo],
  ['P5 · Web · Member portal · Zen Flow · Light · English', 'Home · Schedule · Membership + payments · Check-in QR · Workouts (read) · Messages · No membership', GYMS.zen, 'light', 'en', portalAll],
  ['P5 · Web · Member portal · Iron Peak · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', portalAll],
];

const p5Css = `
.demo-bar{gap:10px;padding:8px 12px;border-radius:10px;background:var(--i-sub, color-mix(in srgb,var(--i-txt) 12%,var(--surface)));align-items:center}
.demo-roles{display:grid;grid-template-columns:repeat(4,1fr);gap:16px;margin:8px 0 20px}.demo-card{align-items:flex-start}.big-ic.sm{width:56px;height:56px}
.lrow-on{outline:2px solid var(--focus);outline-offset:-2px;border-radius:12px}
.screen.web.portal{flex-direction:column;align-items:stretch}.portal-nav{padding:14px 28px;border-bottom:1px solid var(--bd);background:var(--surface);gap:24px}.portal-on{color:var(--t);border-bottom:2px solid var(--bp);padding-bottom:4px}
.portal-body{padding:24px 28px;display:flex;flex-direction:column;gap:16px;max-width:1040px}
.portal-grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}.portal-msg{display:grid;grid-template-columns:320px 1fr;gap:16px}
.portal-qr{padding-top:24px}.qr-card{background:#fff;padding:18px;border-radius:16px;border:1px solid var(--bd)}
.spark{height:56px;border-radius:8px;background:linear-gradient(180deg,color-mix(in srgb,var(--i-txt) 30%,transparent),transparent)}
.count-pill{min-width:22px;height:22px;padding:0 6px;border-radius:999px;background:var(--bp);color:var(--bonp);font-size:12px;font-weight:700;display:flex;align-items:center;justify-content:center}
.bub{max-width:78%;padding:10px 12px;border-radius:14px;background:var(--muted-bg);align-self:flex-start}.bub.mine{align-self:flex-end;background:color-mix(in srgb,var(--bp) 14%,var(--surface))}
.topline{border-top:1px solid var(--bd);padding-top:10px}.kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:16px}
`;

if (process.argv[1] && /p5\.mjs$/.test(process.argv[1])) {
  const boards = specs.map((s) => board(...s));
  writeFileSync(process.argv[2], page('LiftArena Phase 5 mockups', boards, extraCss + p2Css + p5Css));
  console.log('screens', specs.reduce((a, s) => a + s[5].length, 0), 'on', boards.length, 'boards');
}
