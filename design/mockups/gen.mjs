// Generates LiftArena mockups (#46) as one self-contained HTML document.
// Usage (from the repo root): node design/mockups/gen.mjs design/mockups/mockups.html
// Shared helpers are exported for p1.mjs (Phase 1 screens).
// The CSS variables below are the design tokens from design/DESIGN.md (draft of the real theme.css).
import { writeFileSync } from 'node:fs';

let LANG = 'en';
const L = (en, mk) => (LANG === 'mk' ? mk : en);
const money = (n) => (LANG === 'mk' ? `${n.toLocaleString('de-DE')} ден.` : `MKD ${n.toLocaleString('en-US')}`);

// ---------- icons (Lucide, ISC) ----------
const P = {
  home: '<path d="m3 9 9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>',
  calendar: '<rect width="18" height="18" x="3" y="4" rx="2"/><line x1="16" x2="16" y1="2" y2="6"/><line x1="8" x2="8" y1="2" y2="6"/><line x1="3" x2="21" y1="10" y2="10"/>',
  qr: '<rect width="5" height="5" x="3" y="3" rx="1"/><rect width="5" height="5" x="16" y="3" rx="1"/><rect width="5" height="5" x="3" y="16" rx="1"/><path d="M21 16h-3a2 2 0 0 0-2 2v3"/><path d="M21 21v.01"/><path d="M12 7v3a2 2 0 0 1-2 2H7"/><path d="M3 12h.01"/><path d="M12 3h.01"/><path d="M12 16v.01"/><path d="M16 12h1"/><path d="M21 12v.01"/><path d="M12 21v-1"/>',
  dumbbell: '<path d="M6 7v10"/><path d="M18 7v10"/><path d="M3 9v6"/><path d="M21 9v6"/><path d="M6 12h12"/>',
  user: '<circle cx="12" cy="8" r="4"/><path d="M20 21a8 8 0 0 0-16 0"/>',
  users: '<path d="M16 21v-2a4 4 0 0 0-4-4H6a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M22 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>',
  inbox: '<polyline points="22 12 16 12 14 15 10 15 8 12 2 12"/><path d="M5.45 5.11 2 12v6a2 2 0 0 0 2 2h16a2 2 0 0 0 2-2v-6l-3.45-6.89A2 2 0 0 0 16.76 4H7.24a2 2 0 0 0-1.79 1.11z"/>',
  check: '<path d="M20 6 9 17l-5-5"/>',
  x: '<path d="M18 6 6 18"/><path d="m6 6 12 12"/>',
  chevR: '<path d="m9 18 6-6-6-6"/>',
  chevL: '<path d="m15 18-6-6 6-6"/>',
  chevD: '<path d="m6 9 6 6 6-6"/>',
  bell: '<path d="M6 8a6 6 0 0 1 12 0c0 7 3 9 3 9H3s3-2 3-9"/><path d="M10.3 21a1.94 1.94 0 0 0 3.4 0"/>',
  msg: '<path d="M7.9 20A9 9 0 1 0 4 16.1L2 22Z"/>',
  alert: '<circle cx="12" cy="12" r="10"/><line x1="12" x2="12" y1="8" y2="12"/><line x1="12" x2="12.01" y1="16" y2="16"/>',
  triangle: '<path d="m21.73 18-8-14a2 2 0 0 0-3.48 0l-8 14A2 2 0 0 0 4 21h16a2 2 0 0 0 1.73-3"/><path d="M12 9v4"/><path d="M12 17h.01"/>',
  clock: '<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>',
  search: '<circle cx="11" cy="11" r="8"/><path d="m21 21-4.3-4.3"/>',
  plus: '<path d="M5 12h14"/><path d="M12 5v14"/>',
  grid: '<rect width="7" height="9" x="3" y="3" rx="1"/><rect width="7" height="5" x="14" y="3" rx="1"/><rect width="7" height="9" x="14" y="12" rx="1"/><rect width="7" height="5" x="3" y="16" rx="1"/>',
  scan: '<path d="M3 7V5a2 2 0 0 1 2-2h2"/><path d="M17 3h2a2 2 0 0 1 2 2v2"/><path d="M21 17v2a2 2 0 0 1-2 2h-2"/><path d="M7 21H5a2 2 0 0 1-2-2v-2"/>',
  tag: '<path d="M12.586 2.586A2 2 0 0 0 11.172 2H4a2 2 0 0 0-2 2v7.172a2 2 0 0 0 .586 1.414l8.704 8.704a2.426 2.426 0 0 0 3.42 0l6.58-6.58a2.426 2.426 0 0 0 0-3.42z"/><circle cx="7.5" cy="7.5" r=".5"/>',
  gear: '<circle cx="12" cy="12" r="3"/><path d="M12 2v3M12 19v3M4.9 4.9l2.1 2.1M17 17l2.1 2.1M2 12h3M19 12h3M4.9 19.1 7 17M17 7l2.1-2.1"/>',
  chart: '<path d="M3 3v18h18"/><path d="M18 17V9"/><path d="M13 17V5"/><path d="M8 17v-3"/>',
  card: '<rect width="20" height="14" x="2" y="5" rx="2"/><line x1="2" x2="22" y1="10" y2="10"/>',
  file: '<path d="M15 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V7Z"/><path d="M14 2v4a2 2 0 0 0 2 2h4"/>',
  upload: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="17 8 12 3 7 8"/><line x1="12" x2="12" y1="3" y2="15"/>',
  pin: '<path d="M20 10c0 6-8 12-8 12s-8-6-8-12a8 8 0 0 1 16 0Z"/><circle cx="12" cy="10" r="3"/>',
  bag: '<path d="M6 2 3 6v14a2 2 0 0 0 2 2h14a2 2 0 0 0 2-2V6l-3-4Z"/><path d="M3 6h18"/><path d="M16 10a4 4 0 0 1-8 0"/>',
  wifiOff: '<path d="M12 20h.01"/><path d="M8.5 16.43a5 5 0 0 1 7 0"/><path d="M2 8.82a15 15 0 0 1 4.17-2.65"/><path d="M10.66 5c4.01-.36 8.14.9 11.34 3.76"/><path d="M5 12.86a10 10 0 0 1 5.17-2.69"/><path d="m2 2 20 20"/>',
};
const icon = (n, s = 24, cls = '') => `<svg class="ic ${cls}" width="${s}" height="${s}" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${P[n]}</svg>`;

// ---------- QR (decorative, deterministic) ----------
function qr(size = 232) {
  const n = 25, m = size / n; let seed = 7; const rnd = () => ((seed = (seed * 16807) % 2147483647) / 2147483647);
  const finder = (x, y) => (x >= 0 && x < 7 && y >= 0 && y < 7) && (x === 0 || x === 6 || y === 0 || y === 6 || (x >= 2 && x <= 4 && y >= 2 && y <= 4));
  const inF = (x, y) => (x < 8 && y < 8) || (x > n - 9 && y < 8) || (x < 8 && y > n - 9);
  let r = '';
  for (let y = 0; y < n; y++) for (let x = 0; x < n; x++) {
    let on;
    if (x < 8 && y < 8) on = finder(x, y);
    else if (x > n - 9 && y < 8) on = finder(x - (n - 7), y);
    else if (x < 8 && y > n - 9) on = finder(x, y - (n - 7));
    else on = !inF(x, y) && rnd() > 0.52;
    if (on) r += `<rect x="${(x * m).toFixed(2)}" y="${(y * m).toFixed(2)}" width="${m.toFixed(2)}" height="${m.toFixed(2)}"/>`;
  }
  return `<svg width="${size}" height="${size}" viewBox="0 0 ${size} ${size}" fill="#09090B">${r}</svg>`;
}

// ---------- small components ----------
const badge = (tone, t) => `<span class="badge b-${tone}">${t}</span>`;
const btn = (v, t, extra = '') => `<span class="btn btn-${v} ${extra}">${t}</span>`;
const avatar = (ini, s = 40) => `<span class="avatar" style="width:${s}px;height:${s}px;font-size:${Math.round(s * 0.36)}px">${ini}</span>`;
const status = () => `<div class="statusbar"><span>9:41</span><span class="sb-r">●●● ▮</span></div>`;

function tabbar(kind, active) {
  const items = kind === 'member'
    ? [['home', L('Home', 'Почетна')], ['calendar', L('Schedule', 'Распоред')], ['qr', L('Check-in', 'Пријава')], ['dumbbell', L('Workouts', 'Тренинзи')], ['user', L('Profile', 'Профил')]]
    : [['clock', L('Today', 'Денес')], ['users', L('My members', 'Мои членови')], ['qr', L('Check-in', 'Пријава')], ['inbox', L('Requests', 'Барања')], ['user', L('Profile', 'Профил')]];
  return `<nav class="tabbar">${items.map(([ic, label], i) => i === 2
    ? `<div class="tab"><span class="tab-qr">${icon('qr', 26)}</span><span class="tab-l ${active === 2 ? 'on' : 'strong'}">${label}</span></div>`
    : `<div class="tab ${active === i ? 'on' : ''}">${icon(ic, 24)}<span class="tab-l">${label}</span></div>`).join('')}</nav>`;
}

// ---------- mobile screens ----------
function mHome(g) {
  return `<div class="screen mobile">${status()}<div class="m-content">
  <header class="row between"><div class="row g3"><span class="logo">${g.ini}</span><div><div class="h heading3">${g.name}</div><div class="caption muted">${L('Center · Skopje', 'Центар · Скопје')}</div></div></div>
  <div class="row g2"><span class="iconbtn">${icon('msg', 22)}</span><span class="iconbtn">${icon('bell', 22)}<span class="dot"></span></span></div></header>
  <div class="card">
    <div class="overline muted">${L('Live now', 'Сега во салата')}</div>
    <div class="row between base"><div class="row g2 base"><span class="display">~42</span><span class="body muted">${L('people in the gym', 'луѓе во салата')}</span></div><span class="caption muted">${L('of 120', 'од 120')}</span></div>
    <div class="bar"><span style="width:35%"></span></div>
    <div class="caption muted">${L('Usually quieter after 20:00', 'Обично помалку гужва по 20:00')}</div>
  </div>
  <div class="card">
    <div class="row between"><span class="overline muted">${L('My membership', 'Моја членарина')}</span>${badge('success', L('Active', 'Активна'))}</div>
    <div class="heading3">${L('Monthly with trainer', 'Месечна со тренер')}</div>
    <div class="caption secondary">${L('Valid until 31 Dec · Trainer: Marko', 'Важи до 31 дек. · Тренер: Марко')}</div>
    <div class="usage"><div class="row between"><span class="label">${L('Group classes', 'Групни часови')}</span><span class="caption muted">${L('5 of 8 left this month', 'уште 5 од 8 овој месец')}</span></div><div class="bar thin"><span style="width:62%"></span></div></div>
    <div class="usage"><div class="row between"><span class="label">${L('Sauna', 'Сауна')}</span><span class="caption muted">${L('3 of 4 left', 'уште 3 од 4')}</span></div><div class="bar thin"><span style="width:75%"></span></div></div>
  </div>
  <div class="row between"><span class="heading2">${L('Up next', 'Следно')}</span><span class="label link">${L('All bookings', 'Сите резервации')}</span></div>
  <div class="card">
    <div class="row between"><span class="heading3">Spin</span>${badge('success', L('Booked', 'Резервирано'))}</div>
    <div class="body secondary">${L('Today · 18:00–18:45 · Studio A', 'Денес · 18:00–18:45 · Студио А')}</div>
    <div class="caption muted">${L('with Marko Ilievski', 'со Марко Илиевски')}</div>
  </div>
  </div>${tabbar('member', 0)}</div>`;
}

function mCheckin(g) {
  return `<div class="screen mobile">${status()}<div class="m-content center-col">
  <div class="col center g1"><div class="h heading1">${L('Check-in', 'Пријава')}</div><div class="caption muted">${g.name} · ${L('Center', 'Центар')}</div></div>
  <div class="qr-card">${qr(232)}
    <div class="row g2 center"><svg width="20" height="20" viewBox="0 0 20 20"><circle cx="10" cy="10" r="8" fill="none" stroke="#E4E4E7" stroke-width="3"/><circle cx="10" cy="10" r="8" fill="none" stroke="var(--brand-primary-on-white)" stroke-width="3" stroke-dasharray="30 50" transform="rotate(-90 10 10)"/></svg><span class="caption" style="color:#52525B">${L('New code in 18 s', 'Нов код за 18 сек.')}</span></div>
  </div>
  <div class="row g3">${avatar('AP', 48)}<div><div class="heading3">${L('Ana Petrovska', 'Ана Петровска')}</div>${badge('success', L('Valid · Monthly with trainer', 'Важечка · Месечна со тренер'))}</div></div>
  <div class="banner b-info">${icon('wifiOff', 18)}<span class="caption">${L('Works offline. Show the code at the front desk or the kiosk.', 'Работи и без интернет. Покажете го кодот на рецепција или на киоскот.')}</span></div>
  </div>${tabbar('member', 2)}</div>`;
}

function mSchedule(g) {
  const days = LANG === 'mk' ? ['Пон', 'Вто', 'Сре', 'Чет', 'Пет', 'Саб', 'Нед'] : ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun'];
  const cell = (time, name, meta, b, color, extra = '') => `<div class="cell ${extra}"><span class="cell-bar" style="background:${color}"></span><div class="cell-time label">${time}</div><div class="cell-main"><div class="body-strong ${extra === 'cancelled' ? 'strike muted' : ''}">${name}</div><div class="caption muted">${meta}</div></div>${b}</div>`;
  return `<div class="screen mobile">${status()}<div class="m-content">
  <div class="h heading1">${L('Schedule', 'Распоред')}</div>
  <div class="seg"><span class="seg-on">${L('Classes', 'Часови')}</span><span>${L('Appointments', 'Термини')}</span><span>${L('Facilities', 'Простории')}</span></div>
  <div class="days">${days.map((d, i) => `<div class="day ${i === 2 ? 'day-on' : ''}"><span class="caption">${d}</span><span class="label">${8 + i}</span>${[0, 2, 4].includes(i) ? '<span class="day-dot"></span>' : ''}</div>`).join('')}</div>
  ${cell('07:00', L('Morning HIIT', 'Утрински HIIT'), L('Studio A · Elena', 'Студио А · Елена'), badge('success', L('Booked', 'Резервирано')), '#F59E0B')}
  ${cell('09:30', 'Pilates', L('Studio B · Ivana', 'Студио Б · Ивана'), badge('warning', L('3 left', 'уште 3')), '#8B5CF6')}
  ${cell('12:15', L('Yoga', 'Јога'), L('Studio B · Ivana', 'Студио Б · Ивана'), badge('danger', L('Cancelled', 'Откажан')), '#10B981', 'cancelled')}
  ${cell('18:00', 'Spin', L('Studio A · Marko', 'Студио А · Марко'), badge('neutral', L('7 left', 'уште 7')), '#3B82F6', 'selected')}
  ${cell('19:30', 'CrossFit', L('Main floor · Marko', 'Главна сала · Марко'), badge('neutral', L('Waitlist', 'Листа на чекање')), '#EF4444')}
  </div>
  <div class="scrim"></div>
  <div class="sheet"><span class="handle"></span>
    <div class="heading2 h">Spin</div>
    <div class="body secondary">${L('Wed 10 Dec · 18:00–18:45 · Studio A', 'Сре 10 дек. · 18:00–18:45 · Студио А')}</div>
    <div class="row g3">${avatar('MI', 32)}<span class="body">${L('Marko Ilievski', 'Марко Илиевски')}</span></div>
    <div class="info-row">${icon('tag', 18)}<span class="caption secondary">${L('Uses 1 of your group classes (4 left after this)', 'Користи 1 групен час (ќе ви останат 4)')}</span></div>
    <div class="info-row">${icon('clock', 18)}<span class="caption secondary">${L('Free cancellation until 16:00', 'Бесплатно откажување до 16:00')}</span></div>
    ${btn('primary', L('Book class', 'Резервирај'), 'full')}
  </div></div>`;
}

function mOffer() {
  const inc = (t, d) => `<div class="row g3 top"><span class="chk">${icon('check', 16)}</span><div><div class="body-strong">${t}</div><div class="caption muted">${d}</div></div></div>`;
  const trainer = (ini, name, spec, b, sel, dis) => `<div class="pick ${sel ? 'pick-on' : ''} ${dis ? 'pick-dis' : ''}"><span class="radio ${sel ? 'radio-on' : ''}"></span>${avatar(ini, 40)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${spec}</div></div>${b}</div>`;
  return `<div class="screen mobile">${status()}<div class="m-content pb-cta">
  <div class="row g2 secondary">${icon('chevL', 22)}<span class="label">${L('Offers', 'Понуди')}</span></div>
  <div><div class="h heading1">${L('Monthly with trainer', 'Месечна со тренер')}</div>
  <div class="row g2 base"><span class="display">${money(2400)}</span><span class="body muted">/ ${L('month', 'месец')}</span></div></div>
  <div class="card g3">
    <div class="overline muted">${L('Included', 'Вклучено')}</div>
    ${inc(L('Gym access', 'Пристап до салата'), L('Unlimited · Center and East', 'Неограничено · Центар и Исток'))}
    ${inc(L('Semi-personal training', 'Полуперсонален тренинг'), L('Unlimited · any time your trainer works', 'Неограничено · кога работи вашиот тренер'))}
    ${inc(L('Sauna', 'Сауна'), L('4 visits per month', '4 посети месечно'))}
  </div>
  <div class="heading2">${L('Choose your trainer', 'Изберете тренер')}</div>
  ${trainer('MI', L('Marko Ilievski', 'Марко Илиевски'), L('Strength · mobility', 'Сила · мобилност'), badge('warning', L('3 spots left', 'уште 3 места')), true)}
  ${trainer('ES', L('Elena Stojanova', 'Елена Стојанова'), L('Weight loss · HIIT', 'Слабеење · HIIT'), badge('neutral', L('Full', 'Пополнето')), false, true)}
  <div class="caption muted">${L('You can change your trainer when the plan renews. Minimum commitment: 3 months.', 'Тренерот може да се смени при обновување. Минимална обврска: 3 месеци.')}</div>
  </div>
  <div class="cta"><div class="row between"><span class="body secondary">${L('Today', 'Денес')}</span><span class="body-strong">${money(2400)}</span></div>${btn('primary', L('Continue to payment', 'Продолжи кон плаќање'), 'full')}</div></div>`;
}

function mWorkout() {
  const set = (n, kg, reps, who, state) => `<div class="set ${state === 'edit' ? 'set-edit' : ''}"><span class="caption muted w24">${n}</span><span class="field-sm ${state === 'edit' ? 'focus' : ''}">${kg}</span><span class="field-sm ${state === 'edit' ? 'placeholder' : ''}">${reps}</span><span class="grow caption muted">${who}</span>${state === 'done' ? `<span class="chk">${icon('check', 16)}</span>` : `<span class="chk off">${icon('check', 16)}</span>`}</div>`;
  return `<div class="screen mobile">${status()}<div class="m-content">
  <div class="row between"><div><div class="h heading1">${L("Today's workout", 'Денешен тренинг')}</div><div class="caption muted">${L('Started 18:05 · with Marko', 'Започнат 18:05 · со Марко')}</div></div>${badge('info', L('Semi-personal', 'Полуперсонален'))}</div>
  <div class="card g2">
    <div class="row between"><span class="heading3">${L('Bench press', 'Бенч прес')}</span><span class="caption muted">${L('Last time: 3 × 8 · 60 kg', 'Минатиот пат: 3 × 8 · 60 kg')}</span></div>
    <div class="set head"><span class="overline muted w24">#</span><span class="overline muted fw">kg</span><span class="overline muted fw">${L('Reps', 'Повт.')}</span><span class="grow"></span></div>
    ${set(1, '60', '8', L('Marko', 'Марко'), 'done')}
    ${set(2, '62.5', '8', L('Marko', 'Марко'), 'done')}
    ${set(3, '62.5', L('reps', 'повт.'), L('you', 'вие'), 'edit')}
    <div class="row g2 link label">${icon('plus', 18)}${L('Add set', 'Додај серија')}</div>
  </div>
  <div class="card g2">
    <div class="row between"><span class="heading3">${L('Dips machine (triceps)', 'Машина за дипс (трицепс)')}</span><span class="caption muted">${L('Last: 3 × 10 · 35 kg', 'Минатиот пат: 3 × 10 · 35 kg')}</span></div>
    ${set(1, '35', '10', L('you', 'вие'), 'done')}
    ${set(2, '40', '8', L('you', 'вие'), 'done')}
  </div>
  <div class="dashed row g2 center label secondary">${icon('plus', 18)}${L('Add exercise', 'Додај вежба')}</div>
  ${btn('primary', L('Finish workout', 'Заврши тренинг'), 'full')}
  </div>${tabbar('member', 3)}</div>`;
}

function mTrainer() {
  const row = (ini, name, sub, right) => `<div class="lrow">${avatar(ini, 40)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${sub}</div></div>${right}</div>`;
  return `<div class="screen mobile">${status()}<div class="m-content">
  <div class="h heading1">${L('My members', 'Мои членови')}</div>
  <div class="input">${icon('search', 18, 'muted')}<span class="body muted">${L('Search members', 'Пребарај членови')}</span></div>
  <div class="overline muted">${L('In the gym now · 3', 'Сега во салата · 3')}</div>
  <div class="list">
  ${row('AP', L('Ana Petrovska', 'Ана Петровска'), L('Semi-personal · in since 17:52', 'Полуперсонален · внатре од 17:52'), btn('secondary', L('Log', 'Запиши'), 'sm'))}
  ${row('BT', L('Bojan Trajkovski', 'Бојан Трајковски'), L('Personal · in since 18:10', 'Персонален · внатре од 18:10'), btn('secondary', L('Log', 'Запиши'), 'sm'))}
  ${row('SN', L('Sara Nikolova', 'Сара Николова'), L('Semi-personal · in since 18:20', 'Полуперсонален · внатре од 18:20'), btn('secondary', L('Log', 'Запиши'), 'sm'))}
  </div>
  <div class="overline muted">${L('All my members · 12', 'Сите мои членови · 12')}</div>
  <div class="list">
  ${row('DK', L('Dimitar Kostov', 'Димитар Костов'), L('Last visit 2 days ago', 'Последна посета пред 2 дена'), icon('chevR', 20, 'muted'))}
  ${row('MJ', L('Marija Jovanovska', 'Марија Јовановска'), L('Switches to you on 1 Jan', 'Преминува кај вас на 1 јан.'), badge('info', L('From 1 Jan', 'Од 1 јан.')))}
  ${row('PS', L('Petar Stefanovski', 'Петар Стефановски'), L('Last visit 9 days ago', 'Последна посета пред 9 дена'), badge('warning', L('Inactive', 'Неактивен')))}
  </div>
  </div>${tabbar('trainer', 1)}</div>`;
}

// ---------- kiosk ----------
function kIdle(g) {
  return `<div class="screen kiosk"><div class="k-top row between"><div class="row g3"><span class="logo lg">${g.ini}</span><span class="h heading1">${g.name}</span></div><span class="heading2 secondary">18:24</span></div>
  <div class="k-mid col center g6"><span class="k-scan">${icon('scan', 140)}</span><div class="h display xl center-t">${L('Scan your QR code', 'Скенирајте го QR-кодот')}</div><div class="body-l secondary center-t">${L('Open the app → Check-in, and hold your phone under the camera.', 'Отворете ја апликацијата → Пријава и држете го телефонот под камерата.')}</div></div>
  <div class="k-foot row center g2"><span class="live-dot"></span><span class="body-l secondary">${L('~42 people in the gym now', '~42 луѓе во салата сега')}</span></div></div>`;
}
function kResult(ok) {
  const tone = ok ? 'success' : 'danger';
  return `<div class="screen kiosk res-${tone}"><div class="k-mid col center g6">
  <span class="res-icon big">${icon(ok ? 'check' : 'x', 96)}</span>
  <div class="display xl res-text center-t">${ok ? L('Welcome, Ana!', 'Добредојде, Ана!') : L('Check-in not allowed', 'Пријавата не е дозволена')}</div>
  <span class="photo">${avatar('AP', 168)}</span>
  <div class="heading1">${L('Ana Petrovska', 'Ана Петровска')}</div>
  <div class="heading2 ${ok ? '' : 'res-text'}">${ok ? L('Monthly with trainer', 'Месечна со тренер') : L('Payment overdue', 'Задоцнето плаќање')}</div>
  <div class="body-l secondary center-t">${ok ? L('Valid until 31 Dec · 2nd visit today', 'Важи до 31 дек. · 2. посета денес') : L('The payment was due 3 days ago. Please see the front desk.', 'Плаќањето доцни 3 дена. Ве молиме јавете се на рецепција.')}</div>
  </div><div class="k-foot center-t caption muted">${L('Returning to the scanner in 3 s', 'Враќање на скенерот за 3 сек.')}</div></div>`;
}

// ---------- web ----------
function sidebar(g, active) {
  const items = [['home', L('Home', 'Почетна')], ['scan', L('Front desk', 'Рецепција')], ['users', L('Members', 'Членови')], ['calendar', L('Schedule', 'Распоред')], ['tag', L('Catalog', 'Каталог')], ['user', L('Staff', 'Персонал')], ['bag', L('Sales', 'Продажба')], ['msg', L('Communication', 'Комуникација')], ['chart', L('Analytics', 'Аналитика')], ['file', L('Audit log', 'Дневник на промени')], ['gear', L('Settings', 'Поставки')]];
  return `<aside class="side"><div class="row g3 side-head"><span class="logo">${g.ini}</span><div><div class="h heading3">${g.name}</div><div class="caption muted">${L('Owner', 'Сопственик')}</div></div></div>
  <div class="loc row between"><span class="row g2">${icon('pin', 16)}<span class="label">${L('Center', 'Центар')}</span></span>${icon('chevD', 16)}</div>
  <nav class="side-nav">${items.map(([ic, t], i) => `<div class="nav ${i === active ? 'nav-on' : ''}">${icon(ic, 18)}<span class="label">${t}</span></div>`).join('')}</nav>
  <div class="side-foot row g3">${avatar('VT', 32)}<div><div class="label">Vasil T.</div><div class="caption muted">${L('Account', 'Сметка')}</div></div></div></aside>`;
}
function topbar(title) {
  return `<div class="topbar row between"><div class="h heading1">${title}</div><div class="row g3"><div class="input w320">${icon('search', 18, 'muted')}<span class="body muted">${L('Search members, phone, email', 'Пребарај членови, телефон, е-пошта')}</span></div><span class="iconbtn">${icon('bell', 20)}<span class="dot"></span></span></div></div>`;
}
function wDashboard(g) {
  const kpi = (t, v, d, tone) => `<div class="card kpi"><div class="caption muted">${t}</div><div class="display">${v}</div><div class="caption ${tone ? 'st-' + tone : 'muted'}">${d}</div></div>`;
  const step = (t, done, action) => `<div class="step row between"><span class="row g3">${done ? `<span class="chk">${icon('check', 14)}</span>` : '<span class="todo"></span>'}<span class="body ${done ? 'muted strike' : ''}">${t}</span></span>${action || ''}</div>`;
  const cls = (time, name, tr, b, c) => `<tr><td class="label">${time}</td><td class="body-strong">${name}</td><td class="body secondary">${tr}</td><td><div class="row g2"><div class="bar thin w120"><span style="width:${(b / c) * 100}%"></span></div><span class="caption muted">${b}/${c}</span></div></td></tr>`;
  const alertRow = (tone, ic, t, a) => `<div class="banner b-${tone}">${icon(ic, 18)}<span class="body grow">${t}</span><span class="label link-plain">${a}</span></div>`;
  return `<div class="screen web">${sidebar(g, 0)}<main class="w-main">${topbar(L('Good morning, Vasil', 'Добро утро, Васил'))}
  <div class="w-body">
   <div class="card setup"><div class="row between"><div><div class="heading2">${L('Finish setting up your gym', 'Завршете го поставувањето')}</div><div class="caption muted">${L('4 of 7 done · your public page goes live when payments are set up', '4 од 7 готово · јавната страница се објавува кога ќе ги поставите плаќањата')}</div></div><div class="bar w200"><span style="width:57%"></span></div></div>
    <div class="steps">${step(L('Branding', 'Бренд'), true)}${step(L('Location and opening hours', 'Локација и работно време'), true)}${step(L('Services and offers', 'Услуги и понуди'), true)}${step(L('Waiver', 'Изјава за одговорност'), true)}
    ${step(L('Payments: connect Stripe or choose cash only', 'Плаќања: поврзете Stripe или само готовина'), false, btn('primary', L('Set up payments', 'Постави плаќања'), 'sm'))}${step(L('Invite your staff', 'Поканете го персоналот'), false, btn('secondary', L('Invite', 'Покани'), 'sm'))}${step(L('Publish your gym page', 'Објавете ја страницата'), false)}</div></div>
   <div class="kpis">${kpi(L('Active members', 'Активни членови'), '312', L('+18 this month', '+18 овој месец'), 'success')}${kpi(L('Check-ins today', 'Пријави денес'), '148', L('Busiest at 18:00', 'Најмногу во 18:00'))}${kpi(L('Revenue this month', 'Приход овој месец'), money(412300), L('+6% vs November', '+6% во однос на ноември'), 'success')}${kpi(L('Payments overdue', 'Задоцнети плаќања'), '6', L('Grace period ends for 2 tomorrow', 'На 2 им истекува рокот утре'), 'danger')}</div>
   <div class="two">
    <div class="card"><div class="row between"><span class="heading2">${L("Today's classes", 'Денешни часови')}</span><span class="label link">${L('Open schedule', 'Отвори распоред')}</span></div>
     <table class="tbl"><tr><th>${L('Time', 'Време')}</th><th>${L('Class', 'Час')}</th><th>${L('Trainer', 'Тренер')}</th><th>${L('Booked', 'Резервирано')}</th></tr>
     ${cls('07:00', L('Morning HIIT', 'Утрински HIIT'), L('Elena Stojanova', 'Елена Стојанова'), 14, 16)}${cls('09:30', 'Pilates', L('Ivana Ristova', 'Ивана Ристова'), 9, 12)}${cls('18:00', 'Spin', L('Marko Ilievski', 'Марко Илиевски'), 5, 12)}${cls('19:30', 'CrossFit', L('Marko Ilievski', 'Марко Илиевски'), 20, 20)}</table></div>
    <div class="card g3"><span class="heading2">${L('Needs attention', 'Потребно внимание')}</span>
     ${alertRow('danger', 'card', L('6 members have overdue payments', '6 членови доцнат со плаќање'), L('View', 'Види'))}
     ${alertRow('warning', 'clock', L('9 memberships expire this week', '9 членарини истекуваат оваа недела'), L('Remind', 'Потсети'))}
     ${alertRow('info', 'file', L('Waiver v2 published: 41 members must sign again', 'Изјава в2 објавена: 41 член треба повторно да потпише'), L('Details', 'Детали'))}
    </div></div>
  </div></main></div>`;
}
function wFrontDesk(g, ok) {
  const tone = ok ? 'success' : 'danger';
  const feed = (t, ini, n, b) => `<div class="lrow"><span class="caption muted w48">${t}</span>${avatar(ini, 32)}<span class="body-strong grow">${n}</span>${b}</div>`;
  return `<div class="screen web">${sidebar(g, 1)}<main class="w-main">${topbar(L('Front desk', 'Рецепција'))}
  <div class="w-body fd">
   <div class="col g4">
    <div class="scanner"><div class="scan-frame"></div><span class="caption scan-hint">${L("Point the camera at the member's QR code", 'Насочете ја камерата кон QR-кодот на членот')}</span></div>
    <div class="result res-${tone}"><span class="res-icon">${icon(ok ? 'check' : 'x', 40)}</span>${avatar('AP', 88)}
     <div class="grow col g1"><div class="heading2 res-text">${ok ? L('Allowed', 'Дозволено') : L('Not allowed: payment overdue', 'Не е дозволено: задоцнето плаќање')}</div><div class="heading3">${L('Ana Petrovska', 'Ана Петровска')}</div>
     <div class="body secondary">${ok ? L('Monthly with trainer · valid until 31 Dec · 2nd visit today', 'Месечна со тренер · важи до 31 дек. · 2. посета денес') : L('Monthly with trainer · payment due 3 days ago (MKD 2,400)', 'Месечна со тренер · плаќањето доцни 3 дена (2.400 ден.)').replace('MKD 2,400', money(2400))}</div></div>
     ${ok ? '' : `<div class="col g2">${btn('primary', L('Record payment', 'Евидентирај плаќање'))}${btn('secondary', L('Open member', 'Отвори член'))}</div>`}</div>
    <div class="input">${icon('search', 18, 'muted')}<span class="body muted">${L('Dead phone? Search by name or phone to check in manually', 'Празна батерија? Пребарајте по име или телефон за рачна пријава')}</span></div>
   </div>
   <div class="card g3"><div class="row between"><span class="heading2">${L('Live check-ins', 'Пријави во живо')}</span><span class="row g2 caption muted"><span class="live-dot"></span>~42 ${L('inside', 'внатре')}</span></div>
    <div class="list">${feed('18:24', 'AP', L('Ana Petrovska', 'Ана Петровска'), ok ? badge('success', L('Allowed', 'Дозволено')) : badge('danger', L('Payment overdue', 'Задоцнето плаќање')))}${feed('18:21', 'BT', L('Bojan Trajkovski', 'Бојан Трајковски'), badge('success', L('Allowed', 'Дозволено')))}${feed('18:19', 'SN', L('Sara Nikolova', 'Сара Николова'), badge('success', L('Allowed', 'Дозволено')))}${feed('18:12', 'GM', L('Goran Mitrevski', 'Горан Митревски'), badge('warning', L('Waiver not signed', 'Непотпишана изјава')))}${feed('18:05', 'MJ', L('Marija Jovanovska', 'Марија Јовановска'), badge('success', L('Allowed', 'Дозволено')))}${feed('17:58', 'DK', L('Dimitar Kostov', 'Димитар Костов'), badge('danger', L('Code expired', 'Истечен код')))}</div></div>
  </div></main></div>`;
}
function wOnboarding(g) {
  const steps = [L('Gym details', 'Податоци'), L('Branding', 'Бренд'), L('Location & hours', 'Локација и време'), L('Services & offers', 'Услуги и понуди'), L('Payments', 'Плаќања'), L('Staff', 'Персонал'), L('Waiver', 'Изјава')];
  const color = (lbl, hex, help) => `<div class="col g2"><span class="label">${lbl}</span><div class="input"><span class="swatch" style="background:${hex}"></span><span class="body">${hex}</span></div><span class="caption muted">${help}</span></div>`;
  const mini = (themeCls) => `<div class="mini ${themeCls}"><div class="h heading3">${g.name}</div><div class="card mini-card"><div class="body-strong">Spin · 18:00</div><div class="caption muted">${L('3 spots left', 'уште 3 места')}</div></div>${btn('primary', L('Book class', 'Резервирај'), 'full')}<div class="row g2">${badge('success', L('Active', 'Активна'))}${badge('brand', 'Premium')}</div><div class="mini-tabs"><span class="tab-qr sm">${icon('qr', 18)}</span></div></div>`;
  return `<div class="screen web onboard"><div class="ob-top row between"><div class="row g3"><span class="logo">L</span><span class="heading3">LiftArena</span></div><span class="caption muted">${L('Trial: 14 days left · no card needed', 'Проба: уште 14 дена · без картичка')}</span></div>
  <div class="stepper">${steps.map((s, i) => `<div class="st ${i < 1 ? 'st-done' : ''} ${i === 1 ? 'st-on' : ''}"><span class="st-n">${i < 1 ? icon('check', 14) : i + 1}</span><span class="caption">${s}</span></div>`).join('<span class="st-line"></span>')}</div>
  <div class="ob-body"><div class="card ob-form g5">
   <div><div class="h heading1">${L('Make it yours', 'Направете ја ваша')}</div><div class="body secondary">${L('Members see these colors and your logo in the app and on your gym page.', 'Членовите ги гледаат овие бои и логото во апликацијата и на вашата страница.')}</div></div>
   <div class="drop row g4">${icon('upload', 28, 'muted')}<div><div class="body-strong">${L('Upload your logo', 'Прикачете лого')}</div><div class="caption muted">${L('SVG or PNG, at least 512 px, transparent background', 'SVG или PNG, најмалку 512 px, проѕирна позадина')}</div></div></div>
   <div class="three">${color(L('Primary', 'Главна'), g.primary, L('Buttons, active tab', 'Копчиња, активно јазиче'))}${color(L('Secondary', 'Секундарна'), g.secondary, L('Avatars, highlights', 'Аватари, нагласувања'))}${color(L('Accent', 'Акцент'), g.accent, L('Small highlights', 'Мали нагласувања'))}</div>
   <div class="col g2"><span class="label">${L('Heading font', 'Фонт за наслови')}</span><div class="input row between"><span class="body" style="font-family:${g.font}">${g.font}</span>${icon('chevD', 18, 'muted')}</div><span class="caption muted">${L('All fonts support Cyrillic', 'Сите фонтови поддржуваат кирилица')}</span></div>
   <div class="banner b-success">${icon('check', 18)}<span class="body">${L(`Text on your primary color is easy to read (${g.contrast}:1). We'll adjust it automatically for dark mode.`, `Текстот на главната боја е лесно читлив (${g.contrast}:1). Автоматски ќе ја прилагодиме за темен режим.`)}</span></div>
   <div class="row between">${btn('ghost', L('Back', 'Назад'))}${btn('primary', L('Continue', 'Продолжи'))}</div>
  </div>
  <div class="col g3"><span class="overline muted">${L('Live preview', 'Преглед во живо')}</span><div class="row g4">${mini('theme-light')}${mini('theme-dark')}</div></div></div></div>`;
}

// ---------- gyms & boards ----------
const GYMS = {
  iron: { key: 'iron', name: 'Iron Peak', ini: 'IP', primary: '#B91C1C', secondary: '#1F2937', accent: '#F59E0B', font: 'Montserrat', contrast: '6.5' },
  zen: { key: 'zen', name: 'Zen Flow', ini: 'ZF', primary: '#0F766E', secondary: '#334155', accent: '#F472B6', font: 'Manrope', contrast: '5.5' },
};
function board(title, sub, gym, theme, lang, screens) {
  LANG = lang;
  return `<section class="board"><div class="board-head"><div class="board-title">${title}</div><div class="board-sub">${sub}</div></div><div class="board-row brand-${gym.key} theme-${theme}">${screens.map((f) => f(gym)).join('')}</div></section>`;
}
const mobileAll = [mHome, mCheckin, mSchedule, mOffer, mWorkout, mTrainer];
const boards = [
  board('Mobile · Iron Peak · Light · English', 'Home · Check-in QR · Schedule + booking sheet · Offer purchase · Workout logging · Trainer "My members"', GYMS.iron, 'light', 'en', mobileAll),
  board('Mobile · Zen Flow · Dark · Македонски', 'Same screens in Macedonian (Cyrillic length check) and dark mode', GYMS.zen, 'dark', 'mk', mobileAll),
  board('Web · Zen Flow · Light · English', 'Owner dashboard · Front desk (allowed) · Onboarding wizard: branding step', GYMS.zen, 'light', 'en', [wDashboard, (g) => wFrontDesk(g, true), wOnboarding]),
  board('Web · Iron Peak · Dark · Македонски', 'Owner dashboard · Front desk (denied) · Onboarding wizard', GYMS.iron, 'dark', 'mk', [wDashboard, (g) => wFrontDesk(g, false), wOnboarding]),
  board('Kiosk · Iron Peak · Light · English', 'Idle · Allowed · Denied (back to idle after 3 s)', GYMS.iron, 'light', 'en', [kIdle, () => kResult(true), () => kResult(false)]),
  board('Kiosk · Zen Flow · Dark · Македонски', 'Idle · Allowed · Denied', GYMS.zen, 'dark', 'mk', [kIdle, () => kResult(true), () => kResult(false)]),
];

const css = `
*{box-sizing:border-box;margin:0;padding:0}
body{background:#D4D4D8;font-family:Inter,sans-serif;padding:64px;display:flex;flex-direction:column;gap:80px}
.theme-light{--canvas:#FAFAFA;--surface:#FFFFFF;--raised:#FFFFFF;--muted-bg:#F4F4F5;--inverse:#18181B;--t1:#18181B;--t2:#52525B;--t3:#71717A;--t4:#A1A1AA;--tinv:#FFFFFF;--bd:#E4E4E7;--bd2:#D4D4D8;--focus:#18181B;
 --s-sub:#DCFCE7;--s-txt:#15803D;--w-sub:#FEF3C7;--w-txt:#B45309;--d-sub:#FEE2E2;--d-txt:#B91C1C;--i-sub:#DBEAFE;--i-txt:#1D4ED8;--shadow:0 1px 2px rgba(9,9,11,.06)}
.theme-dark{--canvas:#09090B;--surface:#18181B;--raised:#27272A;--muted-bg:#27272A;--inverse:#FAFAFA;--t1:#FAFAFA;--t2:#D4D4D8;--t3:#A1A1AA;--t4:#52525B;--tinv:#09090B;--bd:#27272A;--bd2:#3F3F46;--focus:#FAFAFA;
 --s-sub:#052E16;--s-txt:#86EFAC;--w-sub:#451A03;--w-txt:#FCD34D;--d-sub:#450A0A;--d-txt:#FCA5A5;--i-sub:#172554;--i-txt:#93C5FD;--shadow:none}
.brand-iron{--bp:#B91C1C;--bph:#991B1B;--bonp:#FFFFFF;--bs:#1F2937;--bons:#FFFFFF;--ba:#F59E0B;--bona:#111827;--bfont:Montserrat;--brand-primary-on-white:#B91C1C}
.brand-iron.theme-dark,.theme-dark .brand-iron{--bp:#DC2626;--bs:#374151}
.brand-zen{--bp:#0F766E;--bph:#115E59;--bonp:#FFFFFF;--bs:#334155;--bons:#FFFFFF;--ba:#F472B6;--bona:#111827;--bfont:Manrope;--brand-primary-on-white:#0F766E}
.brand-zen.theme-dark{--bs:#475569}
.brand-iron .theme-dark{--bp:#DC2626;--bs:#374151}.brand-iron .theme-light{--bp:#B91C1C;--bs:#1F2937}
.brand-zen .theme-dark{--bs:#475569}.brand-zen .theme-light{--bs:#334155}
.board{display:flex;flex-direction:column;gap:24px}
.board-title{font-size:32px;font-weight:700;color:#18181B}.board-sub{font-size:16px;color:#52525B;margin-top:4px}
.board-row{display:flex;gap:48px;align-items:flex-start}
.screen{background:var(--canvas);color:var(--t1);position:relative;overflow:hidden;flex:none}
.mobile{width:390px;height:844px;border-radius:44px;box-shadow:0 20px 50px rgba(0,0,0,.18)}
.kiosk{width:768px;height:1024px;border-radius:28px;display:flex;flex-direction:column;box-shadow:0 20px 50px rgba(0,0,0,.18)}
.web{width:1440px;height:900px;border-radius:16px;display:flex;box-shadow:0 20px 50px rgba(0,0,0,.18)}
.statusbar{height:48px;display:flex;justify-content:space-between;align-items:center;padding:0 28px;font-size:15px;font-weight:600;color:var(--t1)}
.sb-r{font-size:10px;letter-spacing:2px}
.m-content{padding:4px 16px 120px;display:flex;flex-direction:column;gap:16px}
.center-col{align-items:center;gap:24px;padding-top:16px}
.row{display:flex;align-items:center}.col{display:flex;flex-direction:column}.between{justify-content:space-between}.center{justify-content:center;align-items:center}.base{align-items:baseline}.top{align-items:flex-start}.grow{flex:1;min-width:0}
.g1{gap:4px}.g2{gap:8px}.g3{gap:12px}.g4{gap:16px}.g5{gap:20px}.g6{gap:24px}
.h{font-family:var(--bfont),Inter,sans-serif}
.display{font-size:32px;line-height:40px;font-weight:700;letter-spacing:-.02em}.display.xl{font-size:44px;line-height:52px}
.heading1{font-size:24px;line-height:32px;font-weight:700;letter-spacing:-.01em}.heading2{font-size:20px;line-height:28px;font-weight:600}.heading3{font-size:17px;line-height:24px;font-weight:600}
.body-l{font-size:19px;line-height:28px}.body{font-size:15px;line-height:22px}.body-strong{font-size:15px;line-height:22px;font-weight:600}.label{font-size:14px;line-height:20px;font-weight:500}.caption{font-size:13px;line-height:18px}.overline{font-size:12px;line-height:16px;font-weight:600;letter-spacing:.06em;text-transform:uppercase}
.muted{color:var(--t3)}.secondary{color:var(--t2)}.strong{font-weight:600}.strike{text-decoration:line-through}.center-t{text-align:center}
.link{color:var(--bp)}.link-plain{color:inherit;text-decoration:underline}
.st-success{color:var(--s-txt)}.st-danger{color:var(--d-txt)}
.card{background:var(--surface);border:1px solid var(--bd);border-radius:14px;padding:16px;display:flex;flex-direction:column;gap:8px;box-shadow:var(--shadow)}
.logo{width:40px;height:40px;border-radius:10px;background:var(--bp);color:var(--bonp);display:inline-flex;align-items:center;justify-content:center;font-weight:800;font-size:15px;font-family:var(--bfont),Inter,sans-serif}
.logo.lg{width:64px;height:64px;font-size:24px;border-radius:16px}
.iconbtn{width:40px;height:40px;border-radius:999px;display:inline-flex;align-items:center;justify-content:center;color:var(--t1);position:relative;background:var(--surface);border:1px solid var(--bd)}
.dot{position:absolute;top:8px;right:9px;width:8px;height:8px;border-radius:99px;background:var(--d-txt)}
.bar{height:8px;border-radius:99px;background:var(--muted-bg);overflow:hidden}.bar span{display:block;height:100%;background:var(--bp);border-radius:99px}.bar.thin{height:6px}
.usage{display:flex;flex-direction:column;gap:6px;margin-top:4px}
.badge{display:inline-flex;align-items:center;padding:2px 8px;border-radius:999px;font-size:13px;line-height:18px;font-weight:500;white-space:nowrap}
.b-success{background:var(--s-sub);color:var(--s-txt)}.b-warning{background:var(--w-sub);color:var(--w-txt)}.b-danger{background:var(--d-sub);color:var(--d-txt)}.b-info{background:var(--i-sub);color:var(--i-txt)}.b-neutral{background:var(--muted-bg);color:var(--t2)}.b-brand{background:var(--bp);color:var(--bonp)}
.btn{display:inline-flex;align-items:center;justify-content:center;gap:8px;padding:12px 20px;border-radius:10px;font-size:14px;line-height:20px;font-weight:600;white-space:nowrap}
.btn.full{width:100%}.btn.sm{padding:8px 14px}
.btn-primary{background:var(--bp);color:var(--bonp)}.btn-secondary{background:var(--surface);color:var(--t1);border:1px solid var(--bd2)}.btn-ghost{color:var(--bp)}
.avatar{border-radius:999px;background:var(--bs);color:var(--bons);display:inline-flex;align-items:center;justify-content:center;font-weight:600;flex:none}
.tabbar{position:absolute;left:0;right:0;bottom:0;background:var(--surface);border-top:1px solid var(--bd);display:flex;align-items:flex-end;padding:8px 8px 26px}
.tab{flex:1;display:flex;flex-direction:column;align-items:center;gap:4px;color:var(--t3)}.tab.on{color:var(--bp)}
.tab-l{font-size:12px;line-height:16px;white-space:nowrap}.tab-l.on{color:var(--bp);font-weight:600}
.tab-qr{width:56px;height:56px;border-radius:999px;background:var(--bp);color:var(--bonp);display:flex;align-items:center;justify-content:center;margin-top:-20px}
.tab-qr.sm{width:40px;height:40px;margin:0}
.qr-card{background:#FFFFFF;border-radius:20px;padding:24px;display:flex;flex-direction:column;gap:16px;align-items:center;box-shadow:0 4px 12px rgba(9,9,11,.08),0 1px 3px rgba(9,9,11,.06)}
.banner{display:flex;align-items:center;gap:10px;padding:12px 14px;border-radius:10px}
.seg{display:flex;background:var(--muted-bg);border-radius:10px;padding:4px}.seg span{flex:1;text-align:center;padding:8px 4px;font-size:14px;font-weight:500;color:var(--t2);border-radius:8px}
.seg .seg-on{background:var(--surface);color:var(--t1);box-shadow:0 1px 2px rgba(9,9,11,.08)}
.days{display:flex;justify-content:space-between}.day{width:44px;padding:8px 0;border-radius:12px;display:flex;flex-direction:column;align-items:center;gap:2px;color:var(--t2)}
.day-on{background:var(--bp);color:var(--bonp)}.day-dot{width:4px;height:4px;border-radius:9px;background:currentColor}
.cell{position:relative;display:flex;align-items:center;gap:12px;padding:12px 12px 12px 18px;background:var(--surface);border:1px solid var(--bd);border-radius:14px;overflow:hidden}
.cell.selected{border:2px solid var(--focus)}.cell.cancelled .cell-time{color:var(--t3)}
.cell-bar{position:absolute;left:0;top:0;bottom:0;width:4px}.cell-time{width:44px}.cell-main{flex:1;min-width:0}
.scrim{position:absolute;inset:0;background:rgba(9,9,11,.5)}
.sheet{position:absolute;left:0;right:0;bottom:0;background:var(--raised);border-radius:24px 24px 0 0;padding:12px 20px 32px;display:flex;flex-direction:column;gap:12px;box-shadow:0 -12px 32px rgba(9,9,11,.14)}
.handle{width:40px;height:4px;border-radius:9px;background:var(--bd2);align-self:center;margin-bottom:4px}
.info-row{display:flex;align-items:center;gap:10px;color:var(--t2)}
.chk{width:24px;height:24px;border-radius:999px;background:var(--s-sub);color:var(--s-txt);display:inline-flex;align-items:center;justify-content:center;flex:none}.chk.off{background:var(--muted-bg);color:var(--t4)}
.pick{display:flex;align-items:center;gap:12px;padding:14px;border-radius:14px;border:1px solid var(--bd);background:var(--surface)}
.pick-on{border:2px solid var(--bp)}.pick-dis{opacity:.55}
.radio{width:20px;height:20px;border-radius:99px;border:2px solid var(--bd2);flex:none}.radio-on{border:6px solid var(--bp)}
.pb-cta{padding-bottom:150px}
.cta{position:absolute;left:0;right:0;bottom:0;background:var(--surface);border-top:1px solid var(--bd);padding:14px 16px 30px;display:flex;flex-direction:column;gap:12px}
.set{display:flex;align-items:center;gap:10px}.set.head{margin-top:4px}.w24{width:24px}.fw{width:72px}
.field-sm{width:72px;padding:8px 10px;border-radius:8px;border:1px solid var(--bd2);background:var(--surface);font-size:15px}
.field-sm.focus{border:2px solid var(--focus)}.field-sm.placeholder{color:var(--t3)}
.dashed{border:1.5px dashed var(--bd2);border-radius:14px;padding:14px}
.input{display:flex;align-items:center;gap:10px;padding:11px 12px;border-radius:10px;border:1px solid var(--bd2);background:var(--surface)}
.list{display:flex;flex-direction:column;background:var(--surface);border:1px solid var(--bd);border-radius:14px;overflow:hidden}
.lrow{display:flex;align-items:center;gap:12px;padding:12px 16px;border-bottom:1px solid var(--bd)}.lrow:last-child{border-bottom:none}
.k-top{padding:32px 40px}.k-mid{flex:1;padding:0 64px}.k-foot{padding:32px}.k-scan{color:var(--bp)}
.live-dot{width:10px;height:10px;border-radius:9px;background:var(--s-txt)}
.res-success{background:var(--s-sub)}.res-danger{background:var(--d-sub)}
.res-success .res-text{color:var(--s-txt)}.res-danger .res-text{color:var(--d-txt)}
.res-icon{width:72px;height:72px;border-radius:999px;display:flex;align-items:center;justify-content:center;color:#fff;flex:none}
.res-icon.big{width:160px;height:160px}
.res-success .res-icon{background:#15803D}.res-danger .res-icon{background:#DC2626}
.photo .avatar{border:6px solid var(--surface)}
.side{width:248px;flex:none;background:var(--surface);border-right:1px solid var(--bd);display:flex;flex-direction:column;padding:20px 12px;gap:16px}
.side-head{padding:0 8px}.loc{margin:0 4px;padding:10px 12px;border:1px solid var(--bd2);border-radius:10px;color:var(--t2)}
.side-nav{display:flex;flex-direction:column;gap:2px;flex:1}.nav{display:flex;align-items:center;gap:12px;padding:9px 12px;border-radius:10px;color:var(--t2)}
.nav-on{background:var(--muted-bg);color:var(--t1);font-weight:600}.nav-on .ic{color:var(--bp)}
.side-foot{padding:12px 8px 0;border-top:1px solid var(--bd)}
.w-main{flex:1;display:flex;flex-direction:column;min-width:0}
.topbar{height:76px;padding:0 32px;border-bottom:1px solid var(--bd);background:var(--surface)}.w320{width:360px}
.w-body{padding:24px 32px;display:flex;flex-direction:column;gap:20px}
.setup{gap:16px}.steps{display:grid;grid-template-columns:1fr 1fr;gap:10px 32px}.step{min-height:36px}
.todo{width:24px;height:24px;border-radius:99px;border:2px dashed var(--bd2);flex:none}.w200{width:200px}.w120{width:120px}.w48{width:44px}
.kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:16px}.kpi{gap:4px}
.two{display:grid;grid-template-columns:1.4fr 1fr;gap:16px}
.tbl{width:100%;border-collapse:collapse;margin-top:4px}.tbl th{text-align:left;font-size:12px;font-weight:600;letter-spacing:.06em;text-transform:uppercase;color:var(--t3);padding:8px 0;border-bottom:1px solid var(--bd)}
.tbl td{padding:12px 0;border-bottom:1px solid var(--bd)}
.fd{display:grid;grid-template-columns:1.5fr 1fr;gap:20px}
.scanner{height:300px;border-radius:14px;background:#111114;position:relative;display:flex;align-items:center;justify-content:center}
.scan-frame{width:200px;height:200px;border:4px solid rgba(255,255,255,.85);border-radius:20px}.scan-hint{position:absolute;bottom:16px;color:#D4D4D8}
.result{display:flex;align-items:center;gap:20px;padding:20px;border-radius:14px}
.onboard{flex-direction:column;background:var(--canvas)}.ob-top{padding:20px 40px;border-bottom:1px solid var(--bd);background:var(--surface)}
.stepper{display:flex;align-items:center;gap:8px;padding:20px 40px}.st{display:flex;align-items:center;gap:8px;color:var(--t3)}
.st-n{width:28px;height:28px;border-radius:99px;border:2px solid var(--bd2);display:inline-flex;align-items:center;justify-content:center;font-size:13px;font-weight:600}
.st-on{color:var(--t1);font-weight:600}.st-on .st-n{border-color:var(--focus);color:var(--t1)}.st-done .st-n{background:var(--s-sub);border-color:transparent;color:var(--s-txt)}
.st-line{flex:1;height:2px;background:var(--bd)}
.ob-body{display:flex;gap:40px;padding:8px 40px 40px;align-items:flex-start}.ob-form{width:720px;padding:28px}
.drop{border:1.5px dashed var(--bd2);border-radius:14px;padding:20px}
.three{display:grid;grid-template-columns:repeat(3,1fr);gap:16px}.swatch{width:20px;height:20px;border-radius:6px;flex:none}
.mini{width:240px;padding:16px;border-radius:24px;background:var(--canvas);color:var(--t1);display:flex;flex-direction:column;gap:12px;border:1px solid var(--bd);position:relative}
.mini-card{padding:12px}.mini-tabs{display:flex;justify-content:center;padding-top:4px}
`;

export { L, money, P, icon, qr, badge, btn, avatar, status, tabbar, sidebar, topbar, GYMS, board, css };
export const page = (title, bs, extraCss = '') => `<!doctype html><html><head><meta charset="utf-8"><title>${title}</title><style>${css}${extraCss}</style></head><body>${bs.join('')}</body></html>`;
if (process.argv[1] && /gen\.mjs$/.test(process.argv[1])) {
  const html = page('LiftArena mockups', boards);
  writeFileSync(process.argv[2], html);
  console.log('bytes', html.length);
}
