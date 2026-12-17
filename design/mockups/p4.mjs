// Phase 4 (Extras) screen mockups, issue #181.
// Usage (from the repo root): node design/mockups/p4.mjs design/mockups/mockups-p4.html
// Builds on the helpers and tokens in gen.mjs, p1.mjs, p2.mjs and p3.mjs.
import { writeFileSync } from 'node:fs';
import { L, P, icon, badge, btn, avatar, GYMS, board, page } from './gen.mjs';
import { field, select, tgl, seg, back, chk, ms, web, dialog, tbl, person, chip, extraCss } from './p1.mjs';
import { p2Css } from './p2.mjs';

Object.assign(P, {
  lock: '<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
  trophy: '<path d="M6 9H4.5a2.5 2.5 0 0 1 0-5H6"/><path d="M18 9h1.5a2.5 2.5 0 0 0 0-5H18"/><path d="M4 22h16"/><path d="M10 14.66V17c0 .55-.47.98-.97 1.21C7.85 18.75 7 20.24 7 22"/><path d="M14 14.66V17c0 .55.47.98.97 1.21C16.15 18.75 17 20.24 17 22"/><path d="M18 2H6v7a6 6 0 0 0 12 0V2Z"/>',
  send: '<path d="m22 2-7 20-4-9-9-4Z"/><path d="M22 2 11 13"/>',
  repeat: '<path d="m17 2 4 4-4 4"/><path d="M3 11v-1a4 4 0 0 1 4-4h14"/><path d="m7 22-4-4 4-4"/><path d="M21 13v1a4 4 0 0 1-4 4H3"/>',
  ban: '<circle cx="12" cy="12" r="10"/><path d="m4.9 4.9 14.2 14.2"/>',
  megaphone: '<path d="m3 11 18-5v12L3 14v-3z"/><path d="M11.6 16.8a3 3 0 1 1-5.8-1.6"/>',
  box: '<path d="M21 8a2 2 0 0 0-1-1.73l-7-4a2 2 0 0 0-2 0l-7 4A2 2 0 0 0 3 8v8a2 2 0 0 0 1 1.73l7 4a2 2 0 0 0 2 0l7-4A2 2 0 0 0 21 16Z"/><path d="m3.3 7 8.7 5 8.7-5"/><path d="M12 22V12"/>',
  cash: '<rect width="20" height="12" x="2" y="6" rx="2"/><circle cx="12" cy="12" r="2"/><path d="M6 12h.01M18 12h.01"/>',
  download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><path d="m7 10 5 5 5-5"/><path d="M12 15V3"/>',
  scale: '<path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/>',
});

const n = (en, mk) => L(en, mk);

// ---------- small pieces ----------
const set = (no, kg, reps, who, done = true) => `<div class="set-row ${done ? '' : 'set-todo'}"><span class="caption muted w24">${no}</span><span class="field-sm w80">${kg} kg</span><span class="field-sm w64">${reps}</span><span class="caption muted grow">${who || ''}</span>${done ? chk() : `<span class="chk off">${icon('check', 14)}</span>`}</div>`;
const exCard = (name, last, sets, add = true) => `<div class="card g2"><div class="row between"><span class="heading3">${name}</span>${icon('chevD', 18, 'muted')}</div><span class="caption muted">${last}</span><div class="set-head"><span class="w24">#</span><span class="w80">${n('Weight', 'Тежина')}</span><span class="w64">${n('Reps', 'Повт.')}</span><span class="grow"></span></div>${sets}${add ? `<span class="label link">+ ${n('Add set', 'Додај серија')}</span>` : ''}</div>`;

// Simple line chart as SVG (real charts: Recharts on web, react-native-svg on mobile). Charts use the fixed data colour
// (info blue), never the gym's brand colour: a red brand would make every chart look like a warning.
const line = (pts, w = 300, h = 110, color = 'var(--i-txt)') => {
  const max = Math.max(...pts), min = Math.min(...pts);
  const xy = pts.map((p, i) => `${(i / (pts.length - 1)) * w},${h - 10 - ((p - min) / (max - min || 1)) * (h - 20)}`);
  return `<svg class="chart" viewBox="0 0 ${w} ${h}" width="100%" height="${h}"><polyline fill="none" stroke="${color}" stroke-width="3" stroke-linejoin="round" points="${xy.join(' ')}"/>${xy.map((p) => `<circle cx="${p.split(',')[0]}" cy="${p.split(',')[1]}" r="3.5" fill="${color}"/>`).join('')}</svg>`;
};
const bars = (vals, labels, h = 120) => `<div class="bars" style="height:${h}px">${vals.map((v, i) => `<div class="col center g1 grow"><span class="caption muted">${v}</span><span class="bar-v" style="height:${(v / Math.max(...vals)) * (h - 40)}px"></span><span class="caption muted">${labels[i]}</span></div>`).join('')}</div>`;

// ---------- mobile: workouts ----------
const mWorkoutNow = () => ms(`<div class="row between"><div class="h heading1">${n('Workout', 'Тренинг')}</div>${badge('info', n('Started 17:40', 'Почнат 17:40'))}</div>
  <div class="caption muted">${n('With Marko (semi-personal) · you both can log', 'Со Марко (полуперсонален) · двајцата може да внесувате')}</div>
  ${exCard(n('Bench press', 'Бенч преса'), n('Last time: 3 × 8 at 60 kg', 'Минатиот пат: 3 × 8 со 60 kg'), set(1, 60, 8, '') + set(2, 62.5, 8, n('Marko', 'Марко')) + set(3, 62.5, '', '', false))}
  ${exCard(n('Dips machine (triceps)', 'Машина за дипс (трицепс)'), n('Last time: 3 × 12 at 40 kg', 'Минатиот пат: 3 × 12 со 40 kg'), set(1, 40, 12, ''), true)}
  <div class="row g3">${btn('secondary', '+ ' + n('Add exercise', 'Додај вежба'), 'grow')}${btn('primary', n('Finish', 'Заврши'), 'grow')}</div>`, { tab: 3 });

const mPicker = () => ms(`${back(n('Workout', 'Тренинг'))}<div class="h heading1">${n('Add exercise', 'Додај вежба')}</div>
  ${field('', n('dips', 'дипс'), { icon: 'search' })}
  <div class="list">${[n('Dips machine (triceps)', 'Машина за дипс (трицепс)'), n('Dips (bodyweight)', 'Дипс (со сопствена тежина)')].map((e) => `<div class="lrow"><span class="row-ic">${icon('dumbbell', 20)}</span><div class="grow"><div class="body-strong">${e}</div><div class="caption muted">${n('Last: 12 Dec', 'Последно: 12 дек')}</div></div>${icon('plus', 20, 'muted')}</div>`).join('')}
  <div class="lrow dashed"><span class="row-ic">${icon('plus', 20)}</span><div class="grow"><div class="body-strong">${n('Create “dips”', 'Креирај „дипс“')}</div><div class="caption muted">${n('Saved to your own list', 'Се зачувува во вашата листа')}</div></div></div></div>
  <div class="caption muted">${n('No preset library: you name exercises your way, once.', 'Нема готова листа: вежбите ги именувате вие, еднаш.')}</div>`);

const mHistory = () => ms(`<div class="h heading1">${n('Workouts', 'Тренинзи')}</div>${seg([n('History', 'Историја'), n('Progress', 'Напредок'), n('Body', 'Тело')], 0)}
  <div class="cal-mini">${['M', 'T', 'W', 'T', 'F', 'S', 'S'].map((d) => `<span class="caption muted">${d}</span>`).join('')}${Array.from({ length: 28 }, (_, i) => `<span class="cd ${[1, 3, 6, 8, 10, 13, 15, 17].includes(i) ? 'cd-on' : ''} ${i === 17 ? 'cd-today' : ''}">${i + 1}</span>`).join('')}</div>
  <div class="list">${[[n('Today', 'Денес'), n('Chest & triceps · 5 exercises · 16 sets', 'Гради и трицепс · 5 вежби · 16 серии'), n('with Marko', 'со Марко')], [n('Mon 15 Dec', 'Пон 15 дек'), n('Legs · 4 exercises · 14 sets', 'Нозе · 4 вежби · 14 серии'), n('solo', 'сам')]].map(([d, t, w]) => `<div class="lrow"><div class="grow"><div class="body-strong">${d}</div><div class="caption muted">${t} · ${w}</div></div>${icon('chevR', 20, 'muted')}</div>`).join('')}</div>`, { tab: 3 });

const mProgress = () => ms(`${back(n('Workouts', 'Тренинзи'))}<div class="h heading1">${n('Bench press', 'Бенч преса')}</div>
  <div class="row g3"><div class="card grow g1">${icon('trophy', 20, 'st-warning')}<span class="caption muted">${n('Heaviest', 'Најтешко')}</span><span class="heading2">70 kg</span></div><div class="card grow g1">${icon('chart', 20, 'muted')}<span class="caption muted">${n('Est. 1-rep max', 'Проц. 1 повторување')}</span><span class="heading2">78 kg</span></div></div>
  <div class="card g2"><div class="row between"><span class="label">${n('Best set per workout', 'Најдобра серија по тренинг')}</span><span class="caption muted">${n('3 months', '3 месеци')}</span></div>${line([55, 57.5, 57.5, 60, 62.5, 62.5, 65, 67.5, 70])}<div class="caption muted">${n('Personal records are calculated from your sets, never typed.', 'Рекордите се пресметуваат од сериите, не се внесуваат.')}</div></div>`);

const mBody = () => ms(`${back(n('Workouts', 'Тренинзи'))}<div class="h heading1">${n('Body', 'Тело')}</div>
  <div class="card g2"><div class="row between"><span class="label">${n('Body weight', 'Телесна тежина')}</span><span class="body-strong">81.4 kg</span></div>${line([84.2, 83.8, 83.1, 82.9, 82.4, 81.9, 81.4], 300, 100, 'var(--i-txt)')}</div>
  <div class="list">${[['17.12', '81.4 kg', '18 %'], ['10.12', '81.9 kg', '—'], ['03.12', '82.4 kg', '19 %']].map(([d, w, f]) => `<div class="lrow"><span class="row-ic">${icon('scale', 20)}</span><div class="grow"><div class="body-strong">${w}</div><div class="caption muted">${d}${f !== '—' ? ` · ${n('body fat', 'масти')} ${f}` : ''}</div></div></div>`).join('')}</div>`, { cta: btn('primary', '+ ' + n('Add measurement', 'Додај мерење'), 'full') });

const mWorkoutsEmpty = () => ms(`<div class="h heading1">${n('Workouts', 'Тренинзи')}</div><div class="col center g4 welcome"><span class="big-ic">${icon('dumbbell', 40)}</span><div class="heading2">${n('No workouts yet', 'Сè уште нема тренинзи')}</div><div class="body secondary center-t">${n('Start one when you train. Your trainer can log into the same workout.', 'Започнете кога тренирате. Тренерот може да внесува во истиот тренинг.')}</div>${btn('primary', n('Start workout', 'Започни тренинг'), 'full')}</div>`, { tab: 3 });

const mTrainerLog = () => ms(`${back(n('My members', 'Мои членови'))}<div class="row g3">${avatar('AP', 44)}<div><div class="heading2">${n('Ana Petrovska', 'Ана Петровска')}</div><div class="caption st-success">${n('In the gym since 17:35', 'Во салата од 17:35')}</div></div></div>
  ${exCard(n('Squat', 'Чучњеви'), n('Last time: 4 × 6 at 70 kg', 'Минатиот пат: 4 × 6 со 70 kg'), set(1, 70, 6, n('Ana', 'Ана')) + set(2, 72.5, 6, n('you', 'вие')))}
  <div class="info-row top">${icon('lock', 18)}<span class="caption secondary grow">${n('You can change only the sets you logged. Ana sees everything you add.', 'Може да ги менувате само сериите што вие ги внесовте. Ана гледа сè што додавате.')}</span></div>${btn('secondary', '+ ' + n('Add exercise', 'Додај вежба'), 'full')}`, { tab: 1, tabKind: 'staff' });

// ---------- mobile: messages ----------
const conv = (ini, name, last, time, unread) => `<div class="lrow">${avatar(ini, 40)}<div class="grow"><div class="row between"><span class="${unread ? 'body-strong' : 'body'}">${name}</span><span class="caption muted">${time}</span></div><span class="caption ${unread ? '' : 'muted'}">${last}</span></div>${unread ? `<span class="count-pill">${unread}</span>` : ''}</div>`;
const mConvs = (g) => ms(`${back(n('Home', 'Почетна'))}<div class="row between"><div class="h heading1">${n('Messages', 'Пораки')}</div>${btn('secondary', '+ ' + n('New', 'Нова'))}</div>
  <div class="list">${conv(g.ini, g.name + ' · ' + n('reception', 'рецепција'), n('Yes, the sauna is open until 22:00.', 'Да, сауната работи до 22:00.'), '17:20', 1)}${conv('MI', n('Marko (trainer)', 'Марко (тренер)'), n('Great job today! Rest tomorrow.', 'Одлично денес! Утре одмор.'), n('Mon', 'Пон'), 0)}</div>`);

const bub = (mine, text, time, read) => `<div class="bub ${mine ? 'mine' : ''}"><span class="body">${text}</span><span class="caption muted">${time}${mine && read ? ' · ' + n('Seen', 'Видено') : ''}</span></div>`;
const mChat = (g) => ms(`${back(n('Messages', 'Пораки'))}<div class="row g3"><span class="logo">${g.ini}</span><div><div class="heading3">${g.name}</div><div class="caption muted">${n('Reception answers 08:00–22:00', 'Рецепцијата одговара 08:00–22:00')}</div></div></div>
  <div class="col g2 chat">${bub(true, n('Hi! Is the sauna open tonight?', 'Здраво! Дали сауната работи вечерва?'), '17:12', true)}${bub(false, n('Yes, the sauna is open until 22:00.', 'Да, сауната работи до 22:00.'), '17:20')}</div>`, { cta: `<div class="row g2">${field('', n('Write a message…', 'Напишете порака…'), { ph: true, cls: 'grow' })}<span class="send">${icon('send', 20)}</span></div>` });

const mBlocked = () => ms(`${back(n('Messages', 'Пораки'))}<div class="row g3">${avatar('BT', 40)}<div class="heading3">${n('Bojan Trajkovski', 'Бојан Трајковски')}</div></div>
  <div class="col g2 chat">${bub(false, n('Why won’t you answer me??', 'Зошто не ми одговарате??'), '23:41')}</div>
  <div class="banner b-neutral">${icon('ban', 18)}<span class="caption grow">${n('You blocked this member. They can’t send you messages. Managers can see reported conversations.', 'Го блокиравте членот. Не може да ви праќа пораки. Менаџерите ги гледаат пријавените разговори.')}</span></div>`, { cta: btn('secondary', n('Unblock', 'Одблокирај'), 'full') });

// ---------- mobile: recurring appointments ----------
const mSeries = () => ms(`${back(n('Personal training', 'Персонален тренинг'))}<div class="h heading1">${n('Repeat weekly', 'Повторувај неделно')}</div>
  ${select(n('Day and time', 'Ден и време'), n('Tuesday 07:00 · 60 min', 'Вторник 07:00 · 60 мин'))}${select(n('For', 'Колку'), n('8 weeks (6 Jan – 24 Feb)', '8 недели (6 јан – 24 фев)'))}
  <div class="card g2"><span class="label">${n('Dates', 'Датуми')}</span>${['06.01', '13.01', '20.01', '27.01'].map((d) => `<div class="row between"><span class="body">${n('Tue', 'Вто')} ${d} 07:00</span>${badge('success', n('Free', 'Слободно'))}</div>`).join('')}<div class="row between"><span class="body">${n('Tue', 'Вто')} 03.02 07:00</span>${badge('warning', n('Marko busy · move to 08:00?', 'Марко зафатен · во 08:00?'))}</div><span class="caption muted">+ 3 ${n('more', 'уште')}</span></div>
  <div class="banner b-warning">${icon('alert', 18)}<span class="caption grow">${n('Your package has 5 sessions left; 8 are needed. The last 3 will need a renewal.', 'Пакетот има уште 5 термини; потребни се 8. За последните 3 ќе треба обнова.')}</span></div>`, { cta: btn('primary', n('Send request for 8 sessions', 'Испрати барање за 8 термини'), 'full') });

const mSeriesApprove = () => ms(`<div class="h heading1">${n('Requests', 'Барања')}</div>
  <div class="card g3"><div class="row g3">${avatar('AP', 40)}<div class="grow"><div class="body-strong">${n('Ana Petrovska', 'Ана Петровска')}</div><div class="caption muted">${n('Personal training · every Tue 07:00 · 8 weeks', 'Персонален тренинг · секој вто 07:00 · 8 недели')}</div></div>${icon('repeat', 20, 'muted')}</div>
  <div class="caption secondary">${n('1 date moved to 08:00 (you teach Spin at 07:00 on 3 Feb).', '1 датум поместен во 08:00 (имате Spin во 07:00 на 3 фев).')}</div>
  <div class="row g3">${btn('secondary', n('Decline', 'Одбиј'), 'grow')}${btn('primary', n('Approve all 8', 'Одобри ги сите 8'), 'grow')}</div></div>`, { tab: 3, tabKind: 'staff' });

// ---------- web: audit log ----------
const wAudit = (g) => web(g, 9, n('Audit log', 'Дневник на промени'), `<div class="row g3">${select('', n('All actions', 'Сите дејства'), { cls: 'w200' })}${select('', n('Anyone', 'Сите луѓе'), { cls: 'w200' })}${select('', n('Last 30 days', 'Последни 30 дена'), { cls: 'w200' })}</div>
  <div class="card">${tbl([n('When', 'Кога'), n('Who', 'Кој'), n('What', 'Што'), n('Details', 'Детали')], [
    ['17.12 18:04', person('VT', 'Vasil T.', n('Owner', 'Сопственик')), badge('warning', n('Payment refunded', 'Вратено плаќање')), `<span class="body">${n('Ana Petrovska · 1.800 MKD of 3.000', 'Ана Петровска · 1.800 ден. од 3.000')}</span><div class="caption muted">${n('Reason: moved abroad', 'Причина: се преселува')}</div>`],
    ['17.12 09:12', person('EK', n('Elena K.', 'Елена К.'), n('Manager · Center', 'Менаџер · Центар')), badge('neutral', n('Time entry corrected', 'Поправена евиденција')), `<span class="body">${n('Marko: out 21:00 → 19:30', 'Марко: одјава 21:00 → 19:30')}</span><div class="caption muted">${n('Reason: forgot to clock out', 'Причина: заборавил одјава')}</div>`],
    ['16.12 15:40', person('VT', 'Vasil T.', n('Owner', 'Сопственик')), badge('neutral', n('Offer price changed', 'Променета цена')), `<span class="body">${n('Monthly: 1.800 → 1.990 MKD', 'Месечна: 1.800 → 1.990 ден.')}</span><div class="caption muted">${n('Existing members keep their price', 'Постоечките членови ја задржуваат цената')}</div>`],
  ])}</div><div class="info-row top">${icon('lock', 18)}<span class="caption secondary grow">${n('Entries can’t be changed or deleted, not even by the owner.', 'Записите не може да се менуваат ниту бришат, ни од сопственикот.')}</span></div>`);

// ---------- web: messaging ----------
const wInbox = (g) => web(g, 7, n('Communication', 'Комуникација'), `<div class="row g2">${chip(n('Inbox (3)', 'Сандаче (3)'), true)}${chip(n('Announcements', 'Објави'))}${chip(n('Reported (1)', 'Пријавени (1)'))}</div>
  <div class="msg-wrap"><div class="card msg-list">${conv('AP', n('Ana Petrovska', 'Ана Петровска'), n('Is the sauna open tonight?', 'Дали сауната работи вечерва?'), '17:12', 1)}${conv('GS', n('Goran Stojanov', 'Горан Стојанов'), n('Can I freeze my plan in January?', 'Може да ја замрзнам во јануари?'), '16:02', 2)}${conv('MM', n('Maja M.', 'Маја М.'), n('Thanks!', 'Фала!'), n('Mon', 'Пон'), 0)}</div>
  <div class="card msg-view g3"><div class="row between">${person('AP', n('Ana Petrovska', 'Ана Петровска'), n('Monthly with trainer · active', 'Месечна со тренер · активна'))}<span class="row g3">${btn('ghost', n('Open member', 'Отвори член'))}${btn('ghost', n('Block', 'Блокирај'))}</span></div><div class="col g2 chat">${bub(false, n('Hi! Is the sauna open tonight?', 'Здраво! Дали сауната работи вечерва?'), '17:12')}</div><div class="row g2">${field('', n('Reply as Iron Peak reception…', 'Одговорете како рецепција…'), { ph: true, cls: 'grow' })}${btn('primary', n('Send', 'Испрати'))}</div></div></div>`);

// ---------- web: announcements ----------
const wAnnounce = (g) => web(g, 7, n('Communication', 'Комуникација'), `<div class="row g2">${chip(n('Inbox (3)', 'Сандаче (3)'))}${chip(n('Announcements', 'Објави'), true)}${chip(n('Reported (1)', 'Пријавени (1)'))}</div>
  <div class="ann-wrap"><div class="card g4"><div class="heading2">${n('New announcement', 'Нова објава')}</div>
  <div class="col g2"><span class="label">${n('Who gets it (all must match)', 'Кој ја добива (сè мора да важи)')}</span><div class="row g2 wrap">${chip(n('Members', 'Членови'), true)}${chip(n('Center', 'Центар'), true)}${chip(n('Active membership', 'Активна членарина'), true)}${chip(n('No check-in for 14 days', 'Без пријава 14 дена'), true)}${chip('+ ' + n('Add filter', 'Додај филтер'))}</div></div>
  ${seg(['Македонски', 'English'], 0)}${field(n('Title', 'Наслов'), n('We miss you!', 'Ни недостигате!'))}${field(n('Message', 'Порака'), n('New spin bikes are here. Come try them this week.', 'Стигнаа нови велосипеди за спин. Пробајте ги оваа недела.'))}
  <div class="row between"><span class="body">${n('Also send by email', 'Испрати и по е-пошта')}</span>${tgl(false)}</div>
  <div class="row between">${select('', n('Send now', 'Испрати сега'), { cls: 'w200' })}${btn('primary', n('Send to 143 people', 'Испрати до 143 луѓе'))}</div></div>
  <div class="card g3 preview"><span class="overline muted">${n('Reaches', 'Стигнува до')}</span><span class="display">143</span><span class="caption muted">${n('people right now · 12 turned announcements off (they still see it in the app)', 'луѓе сега · 12 ги исклучиле објавите (сепак ја гледаат во апликацијата)')}</span><div class="nrow unread">${icon('megaphone', 18)}<div class="grow col g1"><span class="body-strong">${n('We miss you!', 'Ни недостигате!')}</span><span class="caption secondary">${n('New spin bikes are here…', 'Стигнаа нови велосипеди…')}</span></div></div></div></div>`);

const wAnnounceZero = (g) => web(g, 7, n('Communication', 'Комуникација'), `<div class="card g3 w560"><div class="row g2 wrap">${chip(n('Members', 'Членови'), true)}${chip(n('Offer: PT 12 sessions', 'Понуда: ПТ 12 термини'), true)}${chip(n('Joined in the last 7 days', 'Зачленети во последните 7 дена'), true)}</div><div class="banner b-neutral">${icon('users', 18)}<span class="caption grow">${n('Nobody matches all filters. Remove one to reach people.', 'Никој не ги исполнува сите филтри. Тргнете еден за да стигнете до луѓе.')}</span></div>${btn('primary', n('Send to 0 people', 'Испрати до 0 луѓе'), 'is-off')}</div>`);

// ---------- web: POS ----------
const wProducts = (g) => web(g, 6, n('Sales', 'Продажба'), `<div class="row g2">${chip(n('Till', 'Каса'))}${chip(n('Products', 'Производи'), true)}${chip(n('Cash drawer', 'Каса (готовина)'))}<span class="grow"></span>${btn('secondary', '+ ' + n('Delivery', 'Испорака'))}${btn('primary', '+ ' + n('Product', 'Производ'))}</div>
  <div class="card">${tbl([n('Product', 'Производ'), n('Category', 'Категорија'), n('Price', 'Цена'), n('In stock · Center', 'На залиха · Центар')], [
    [`<span class="body-strong">Protein bar</span>`, n('Snacks', 'Грицки'), '120 MKD', `<span class="row g2">${badge('warning', n('Low: 4', 'Малку: 4'))}</span>`],
    [`<span class="body-strong">${n('Water 0.5 l', 'Вода 0,5 л')}</span>`, n('Drinks', 'Пијалаци'), '50 MKD', '86'],
    [`<span class="body-strong">${n('Gym towel', 'Пешкир')}</span>`, n('Merch', 'Опрема'), '450 MKD', n('Not tracked', 'Без залиха')],
  ])}</div>`);

const wTill = (g) => web(g, 6, n('Sales', 'Продажба'), `<div class="row g2">${chip(n('Till', 'Каса'), true)}${chip(n('Products', 'Производи'))}${chip(n('Cash drawer', 'Каса (готовина)'))}</div>
  <div class="till"><div class="grid-p">${[['Protein bar', '120'], [n('Water', 'Вода'), '50'], [n('Shake', 'Шејк'), '180'], [n('Towel', 'Пешкир'), '450'], [n('Day pass', 'Дневна'), '300'], ['Creatine', '1.200']].map(([p, c]) => `<div class="card tile"><span class="body-strong">${p}</span><span class="caption muted">${c} MKD</span></div>`).join('')}</div>
  <div class="card g3"><div class="row between"><span class="heading3">${n('Sale', 'Продажба')}</span>${person('AP', n('Ana Petrovska', 'Ана Петровска'), '')}</div>${[['2 × Protein bar', '240'], [n('1 × Water', '1 × Вода'), '50']].map(([a, b]) => `<div class="row between"><span class="body">${a}</span><span class="body">${b} MKD</span></div>`).join('')}<div class="row between topline"><span class="heading3">${n('Total', 'Вкупно')}</span><span class="heading2">290 MKD</span></div>${seg([n('Cash', 'Готовина'), n('Card (terminal)', 'Картичка'), n('Card on file', 'Зачувана картичка')], 0)}${btn('primary', n('Take 290 MKD', 'Наплати 290 ден.'), 'full')}<span class="caption muted center-t">${n('Receipt says “Not a fiscal receipt”.', 'Сметката гласи „Не е фискална сметка“.')}</span></div></div>`);

const wDrawer = (g) => web(g, 6, n('Sales', 'Продажба'), `<div class="row g2">${chip(n('Till', 'Каса'))}${chip(n('Products', 'Производи'))}${chip(n('Cash drawer', 'Каса (готовина)'), true)}</div>`, { overlay: dialog(n('Close the cash drawer', 'Затвори ја касата'), `<div class="col g3"><div class="row between"><span class="body">${n('Opened 08:00 by Maja with', 'Отворена 08:00 од Маја со')}</span><span class="body-strong">2.000 MKD</span></div><div class="row between"><span class="body">${n('Cash sales today', 'Готовинска продажба денес')}</span><span class="body-strong">+ 6.840 MKD</span></div><div class="row between topline"><span class="body-strong">${n('Expected in the drawer', 'Очекувано во касата')}</span><span class="heading3">8.840 MKD</span></div>${field(n('Counted', 'Изброено'), '8.800 MKD')}<div class="banner b-warning">${icon('alert', 18)}<span class="caption grow">${n('40 MKD short. Managers see this in the shift report.', 'Недостасуваат 40 ден. Менаџерите го гледаат ова во извештајот.')}</span></div>${field(n('Note', 'Белешка'), n('Change given wrong once?', 'Погрешно кусур?'), { ph: true })}</div>`, btn('ghost', n('Cancel', 'Откажи')) + btn('primary', n('Close drawer', 'Затвори каса'))) });

// ---------- web: analytics ----------
const kpi = (t, v, d, tone) => `<div class="card kpi"><div class="caption muted">${t}</div><div class="display">${v}</div><div class="caption ${tone ? 'st-' + tone : 'muted'}">${d}</div></div>`;
const heat = () => {
  const days = [n('Mon', 'Пон'), n('Tue', 'Вто'), n('Wed', 'Сре'), n('Thu', 'Чет'), n('Fri', 'Пет'), n('Sat', 'Саб'), n('Sun', 'Нед')];
  const hours = [7, 9, 11, 13, 15, 17, 19, 21];
  const v = (d, h) => Math.max(0.08, Math.min(1, (h >= 17 && h <= 19 ? 0.9 : h === 7 ? 0.55 : 0.3) - (d > 4 ? 0.25 : 0) + ((d * 7 + h) % 5) * 0.04));
  return `<div class="heat"><span></span>${hours.map((h) => `<span class="caption muted">${h}</span>`).join('')}${days.map((d, i) => `<span class="caption muted">${d}</span>${hours.map((h) => `<span class="hc" style="opacity:${v(i, h).toFixed(2)}" title="${Math.round(v(i, h) * 60)}"></span>`).join('')}`).join('')}</div>`;
};
const wAnalytics = (g) => web(g, 8, n('Analytics', 'Аналитика'), `<div class="row g3">${select('', n('Last 90 days', 'Последни 90 дена'), { cls: 'w200' })}${select('', n('All locations', 'Сите локации'), { cls: 'w200' })}<span class="grow"></span>${btn('secondary', n('Export CSV', 'Извези CSV'))}</div>
  <div class="kpis">${kpi(n('MRR', 'Месечен приход (MRR)'), '412.300', n('▲ 6% vs last month', '▲ 6% од минатиот месец'), 'success')}${kpi(n('Active members', 'Активни членови'), '318', n('+24 new · 9 left', '+24 нови · 9 заминаа'))}${kpi(n('Churn', 'Одлив'), '2.8 %', n('▼ 0.4 points', '▼ 0,4 поени'), 'success')}${kpi(n('Class fill rate', 'Пополнетост на часови'), '74 %', n('No-shows 6 %', 'Непојавувања 6 %'))}</div>
  <div class="an-grid"><div class="card g2"><span class="label">${n('MRR, last 6 months (MKD)', 'MRR, последни 6 месеци (ден.)')}</span>${line([341, 352, 366, 371, 389, 412], 520, 150)}</div><div class="card g2"><span class="label">${n('When people come (check-ins)', 'Кога доаѓаат (пријави)')}</span>${heat()}<span class="caption muted">${n('Darker = more people. Hover a cell for the number.', 'Потемно = повеќе луѓе. Покажете на поле за бројот.')}</span></div>
  <div class="card g2"><span class="label">${n('Revenue by training mode (MKD)', 'Приход по вид тренинг (ден.)')}</span>${bars([228, 131, 53], [n('Solo', 'Сам'), n('Semi-personal', 'Полуперсонален'), n('Personal', 'Персонален')])}</div><div class="card g2"><span class="label">${n('Trainers', 'Тренери')}</span>${tbl([n('Trainer', 'Тренер'), n('Booked / available', 'Зафатено / слободно'), n('Members', 'Членови')], [[n('Marko', 'Марко'), '31 / 40 h · 78 %', '14 / 15'], [n('Elena', 'Елена'), '18 / 30 h · 60 %', '9 / 15']])}</div></div>`);

const wAnalyticsBasic = (g) => web(g, 8, n('Analytics', 'Аналитика'), `<div class="kpis">${kpi(n('MRR', 'Месечен приход (MRR)'), '96.500', n('last 30 days', 'последни 30 дена'))}${kpi(n('Active members', 'Активни членови'), '74', n('+6 new', '+6 нови'))}${kpi(n('Check-ins', 'Пријави'), '1.204', n('last 30 days', 'последни 30 дена'))}${kpi(n('Class fill rate', 'Пополнетост'), '68 %', '')}</div>
  <div class="card g3 dim-box"><div class="row g3">${icon('lock', 22, 'muted')}<div class="grow"><div class="heading3">${n('Charts, full history and CSV are on Pro and Business', 'Графиците, целата историја и CSV се во Pro и Business')}</div><div class="caption muted">${n('You are on Starter. Your numbers are kept; upgrading shows them all.', 'Сте на Starter. Бројките се чуваат; со надградба ги гледате сите.')}</div></div>${btn('primary', n('See plans', 'Види планови'))}</div></div>`);

// ---------- boards ----------
const mobile = [mWorkoutNow, mPicker, mHistory, mProgress, mBody, mWorkoutsEmpty, mTrainerLog, mConvs, mChat, mBlocked, mSeries, mSeriesApprove];
const webAll = [wAudit, wInbox, wAnnounce, wAnnounceZero, wProducts, wTill, wDrawer, wAnalytics, wAnalyticsBasic];

export const specs = [
  ['P4 · Mobile · Workouts, messages, recurring · Iron Peak · Light · English', 'Workout in progress (shared with the trainer, last time, sets) · Exercise picker (own list, create) · History calendar · Progress + personal records · Body weight · No workouts yet · Trainer logging for a member · Conversations · Chat with the gym · Blocked · Weekly series request (conflict, allowance warning) · Provider approves a series', GYMS.iron, 'light', 'en', mobile],
  ['P4 · Mobile · Workouts, messages, recurring · Zen Flow · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.zen, 'dark', 'mk', mobile],
  ['P4 · Web · Audit, communication, sales, analytics · Zen Flow · Light · English', 'Audit log · Gym inbox · Announcement composer + recipient preview · Announcement reaching nobody · Products + stock · Till · Closing the cash drawer · Analytics (full tier) · Analytics (Starter)', GYMS.zen, 'light', 'en', webAll],
  ['P4 · Web · Audit, communication, sales, analytics · Iron Peak · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', webAll],
];

const p4Css = `
.set-head,.set-row{display:flex;align-items:center;gap:10px}.set-head{font-size:12px;color:var(--t);opacity:.65;font-weight:600}.set-todo .field-sm{border-style:dashed}
.w24{width:24px}.w64{width:64px}.w200{width:200px}.w560{width:560px}.wrap{flex-wrap:wrap}
.dashed{border:1px dashed var(--bd);border-radius:12px}
.chart{display:block}
.cal-mini{display:grid;grid-template-columns:repeat(7,1fr);gap:6px;text-align:center}.cd{padding:6px 0;border-radius:8px;font-size:13px}.cd-on{background:var(--bp);color:var(--bonp);font-weight:600}.cd-today{outline:2px solid var(--focus);outline-offset:1px}
.count-pill{min-width:22px;height:22px;padding:0 6px;border-radius:999px;background:var(--bp);color:var(--bonp);font-size:12px;font-weight:700;display:flex;align-items:center;justify-content:center}
.chat{padding:8px 0}.bub{max-width:78%;padding:10px 12px;border-radius:14px;background:var(--muted-bg);display:flex;flex-direction:column;gap:4px;align-self:flex-start}.bub.mine{align-self:flex-end;background:color-mix(in srgb,var(--bp) 14%,var(--surface))}
.send{width:44px;height:44px;border-radius:999px;background:var(--bp);color:var(--bonp);display:flex;align-items:center;justify-content:center;flex:none}
.msg-wrap{display:grid;grid-template-columns:320px 1fr;gap:16px}.msg-list{padding:4px}.msg-view{min-height:360px}
.ann-wrap{display:grid;grid-template-columns:1fr 340px;gap:16px}.preview{align-self:start}
.nrow{display:flex;gap:12px;align-items:flex-start;padding:12px 14px;border-radius:12px}.nrow.unread{background:color-mix(in srgb,var(--bp) 6%,transparent)}
.till{display:grid;grid-template-columns:1fr 360px;gap:16px}.grid-p{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;align-content:start}.tile{display:flex;flex-direction:column;gap:4px;min-height:84px}
.topline{border-top:1px solid var(--bd);padding-top:10px}
.kpis{display:grid;grid-template-columns:repeat(4,1fr);gap:16px}
.an-grid{display:grid;grid-template-columns:1fr 1fr;gap:16px}
.heat{display:grid;grid-template-columns:40px repeat(8,1fr);gap:4px;align-items:center;text-align:center}.hc{height:22px;border-radius:4px;background:var(--i-txt)}
.bars{display:flex;gap:18px;align-items:flex-end}.bar-v{width:44px;border-radius:6px 6px 0 0;background:var(--i-txt)}
.dim-box{border-style:dashed}
.is-off{opacity:.45}
`;

if (process.argv[1] && /p4\.mjs$/.test(process.argv[1])) {
  const boards = specs.map((s) => board(...s));
  writeFileSync(process.argv[2], page('LiftArena Phase 4 mockups', boards, extraCss + p2Css + p4Css));
  console.log('screens', specs.reduce((a, s) => a + s[5].length, 0), 'on', boards.length, 'boards');
}
