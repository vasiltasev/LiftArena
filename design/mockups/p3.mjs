// Phase 3 (Real-time & notifications) screen mockups, issue #163.
// Usage (from the repo root): node design/mockups/p3.mjs design/mockups/mockups-p3.html
// Builds on the helpers and tokens in gen.mjs, p1.mjs and p2.mjs.
import { writeFileSync } from 'node:fs';
import { L, P, icon, badge, btn, avatar, GYMS, board, page } from './gen.mjs';
import { tgl, back, ms, web, extraCss } from './p1.mjs';
import { p2Css } from './p2.mjs';

Object.assign(P, {
  lock: '<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
  moon: '<path d="M12 3a6 6 0 0 0 9 9 9 9 0 1 1-9-9Z"/>',
});

const n = (en, mk) => L(en, mk);
const live = () => `<span class="live">${n('Live', 'Во живо')}</span>`;

// One notification row: unread rows are bold with a dot, never colour alone.
const note = (ic, tone, title, text, time, unread) =>
  `<div class="nrow ${unread ? 'unread' : ''}"><span class="n-ic b-${tone}">${icon(ic, 18)}</span><div class="grow col g1"><div class="row between"><span class="${unread ? 'body-strong' : 'body'}">${title}</span><span class="caption muted">${time}</span></div><span class="caption secondary">${text}</span></div>${unread ? `<span class="n-dot" aria-label="${n('Unread', 'Непрочитано')}"></span>` : ''}</div>`;

const notes = () => [
  note('check', 'success', n('Booked from the waitlist', 'Резервирано од листата на чекање'), n('A spot opened in Spin tonight at 18:00. You are in.', 'Се ослободи место на Spin вечерва во 18:00. Резервирани сте.'), '17:02', true),
  note('x', 'danger', n('Class cancelled', 'Часот е откажан'), n('Pilates tomorrow 09:30 had too few people. Your class was given back.', 'Пилатес утре 09:30 немаше доволно луѓе. Часот ви е вратен.'), '15:00', true),
  note('clock', 'info', n('Starts in 2 hours', 'Почнува за 2 часа'), n('Personal training with Marko at 16:00, Center.', 'Персонален тренинг со Марко во 16:00, Центар.'), '14:00', false),
  note('card', 'warning', n('Membership ends in 3 days', 'Членарината истекува за 3 дена'), n('Renew at the front desk or in the app.', 'Обновете на рецепција или во апликацијата.'), n('Yesterday', 'Вчера'), false),
];

// ---------- mobile ----------
const mHome = (g) => ms(`<header class="row between"><div class="row g3"><span class="logo">${g.ini}</span><div><div class="h heading3">${g.name}</div><div class="caption muted">${n('Center · Skopje', 'Центар · Скопје')}</div></div></div><div class="row g2"><span class="iconbtn">${icon('msg', 22)}</span><span class="iconbtn bell">${icon('bell', 22)}<span class="count">2</span></span></div></header>
  <div class="card"><div class="row between"><span class="overline muted">${n('In the gym now', 'Сега во салата')}</span>${live()}</div><div class="row g2 base"><span class="display">~43</span><span class="body muted">${n('people', 'луѓе')}</span></div><div class="bar"><span style="width:36%"></span></div><div class="caption muted">${n('Updates by itself, no need to refresh', 'Се ажурира само, нема потреба од освежување')}</div></div>`, { tab: 0 });

const mInbox = () => ms(`${back(n('Home', 'Почетна'))}<div class="row between"><div class="h heading1">${n('Notifications', 'Известувања')}</div><span class="label link">${n('Mark all read', 'Сите прочитани')}</span></div>
  <div class="overline muted">${n('Today', 'Денес')}</div><div class="list">${notes().slice(0, 3).join('')}</div>
  <div class="overline muted">${n('Earlier', 'Претходно')}</div><div class="list">${notes()[3]}</div>
  <div class="caption muted center-t">${n('Tap a notification to open what it is about.', 'Допрете известување за да го отворите.')}</div>`);

const mEmpty = () => ms(`${back(n('Home', 'Почетна'))}<div class="h heading1">${n('Notifications', 'Известувања')}</div>
  <div class="col center g4 welcome"><span class="big-ic">${icon('bell', 40)}</span><div class="heading2">${n('Nothing new', 'Нема ништо ново')}</div><div class="body secondary center-t">${n('Bookings, reminders and messages from the gym show up here.', 'Тука се појавуваат резервации, потсетници и пораки од салата.')}</div></div>`);

const pref = (t, sub, push, email, locked) => `<div class="lrow"><div class="grow"><div class="body-strong">${t}</div><div class="caption muted">${locked ? n('Always sent: important for your bookings', 'Секогаш се праќа: важно за резервациите') : sub}</div></div><div class="col center g1"><span class="caption muted">${n('Push', 'Push')}</span>${locked ? icon('lock', 18, 'muted') : tgl(push)}</div>${email === null ? '<span class="w48"></span>' : `<div class="col center g1"><span class="caption muted">${n('Email', 'Е-пошта')}</span>${locked ? icon('lock', 18, 'muted') : tgl(email)}</div>`}</div>`;
const mPrefs = () => ms(`${back(n('Profile', 'Профил'))}<div class="h heading1">${n('Notifications', 'Известувања')}</div>
  <div class="list">${pref(n('Booking confirmed or cancelled', 'Потврдена или откажана резервација'), n('Classes, appointments, facilities', 'Часови, термини, простори'), true, null)}${pref(n('Spot free to claim', 'Слободно место'), n('A waitlist spot anyone can take', 'Место што секој може да го земе'), true, null)}${pref(n('Reminders', 'Потсетници'), n('2 hours before', '2 часа пред'), true, null)}${pref(n('Membership ending', 'Истекување на членарина'), n('A few days before', 'Неколку дена пред'), true, true)}${pref(n('Class cancelled by the gym', 'Час откажан од салата'), '', true, true, true)}${pref(n('Payment failed', 'Неуспешно плаќање'), '', true, true, true)}</div>
  <div class="info-row top">${icon('moon', 18)}<span class="caption secondary grow">${n('Quiet hours 22:00–08:00: push messages wait until morning, except urgent ones.', 'Тивки часови 22:00–08:00: push пораките чекаат до утро, освен итните.')}</span></div>`);

const mPushAsk = (g) => ms(`<div class="col center g4 welcome"><span class="big-ic">${icon('bell', 40)}</span><div class="h heading1 center-t">${n('Get told when it matters', 'Бидете известени кога е важно')}</div><div class="body secondary center-t">${n(`${g.name} tells you when a waitlist spot is yours, a class is cancelled or your training starts soon. Never ads.`, `${g.name} ве известува кога место од листата е ваше, кога часот е откажан или кога тренингот наскоро почнува. Никогаш реклами.`)}</div></div>`, { cta: `${btn('primary', n('Turn on notifications', 'Вклучи известувања'), 'full')}${btn('ghost', n('Not now', 'Не сега'), 'full')}` });

const mClassLive = () => ms(`<div class="banner b-neutral">${icon('wifiOff', 18)}<span class="caption grow">${n('Reconnecting… spots may be a few seconds old', 'Повторно поврзување… местата може да доцнат неколку секунди')}</span></div>${back(n('Schedule', 'Распоред'))}
  <div class="cls-hero" style="--cc:#3B82F6"><span class="overline">Spin</span><div class="h heading1">${n('Today 18:00–18:45', 'Денес 18:00–18:45')}</div><span class="body secondary">${n('Studio A · Marko', 'Студио А · Марко')}</span></div>
  <div class="card"><div class="row between"><span class="body-strong">${n('2 spots left', 'Уште 2 места')}</span>${live()}</div><div class="bar"><span style="width:84%"></span></div><div class="caption muted">${n('10 of 12 booked', '10 од 12 резервирани')}</div></div>`, { cta: btn('primary', n('Book', 'Резервирај'), 'full') });

// ---------- web ----------
const bellDrop = () => `<div class="drop"><div class="row between"><span class="heading3">${n('Notifications', 'Известувања')}</span><span class="label link">${n('Mark all read', 'Сите прочитани')}</span></div><div class="list">${[
  note('alert', 'warning', n('Forgot to clock out?', 'Заборавена одјава?'), n('Marko is still clocked in since yesterday 07:52.', 'Марко е сè уште пријавен од вчера 07:52.'), '08:00', true),
  note('card', 'danger', n('Payment failed', 'Неуспешно плаќање'), n('Ana Petrovska: Monthly with trainer, card declined.', 'Ана Петровска: Месечна со тренер, картичката одбиена.'), '07:31', true),
  note('x', 'neutral', n('Class cancelled', 'Часот е откажан'), n('Pilates 09:30 had 2 of 4 people; 2 members were told.', 'Пилатес 09:30 имаше 2 од 4; 2 члена се известени.'), n('Yesterday', 'Вчера'), false),
].join('')}</div><span class="label link center-t">${n('See all', 'Види ги сите')}</span></div>`;
const wBell = (g) => web(g, 0, n('Home', 'Почетна'), `<div class="card g3"><div class="heading3">${n('Today at a glance', 'Денес накратко')}</div><div class="body secondary">…</div></div>`, { overlay: bellDrop() });

const wInbox = (g) => web(g, -1, n('Notifications', 'Известувања'), `<div class="row g2">${['All', 'Unread'].map((t, i) => `<span class="chip ${i === 1 ? 'chip-on' : ''}">${t === 'All' ? n('All', 'Сите') : n('Unread (2)', 'Непрочитани (2)')}</span>`).join('')}<span class="grow"></span>${btn('ghost', n('Mark all read', 'Сите прочитани'))}</div><div class="card"><div class="list">${notes().join('')}</div></div>`);

const wPrefs = (g) => web(g, -1, n('Account', 'Сметка'), `<div class="card g3"><div class="heading2">${n('Notifications', 'Известувања')}</div><div class="caption muted">${n('Applies to you at every gym. Some notices are always sent.', 'Важи за вас во секоја сала. Некои известувања секогаш се праќаат.')}</div><div class="list">${pref(n('Booking confirmed or cancelled', 'Потврдена или откажана резервација'), n('Classes, appointments, facilities', 'Часови, термини, простори'), true, null)}${pref(n('Reminders', 'Потсетници'), n('2 hours before', '2 часа пред'), false, null)}${pref(n('Membership ending', 'Истекување на членарина'), n('A few days before', 'Неколку дена пред'), true, false)}${pref(n('Payment failed', 'Неуспешно плаќање'), '', true, true, true)}</div></div>`);

const feedRow = (ini, name, sub, ok, fresh) => `<div class="lrow ${fresh ? 'fresh' : ''}">${avatar(ini, 36)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${sub}</div></div>${ok ? badge('success', n('In', 'Внатре')) : badge('danger', n('Denied', 'Одбиено'))}</div>`;
const wDesk = (g) => web(g, 1, n('Front desk', 'Рецепција'), `<div class="ap-wrap"><div class="card g3"><div class="row between"><span class="heading3">${n('Check-ins', 'Пријави')}</span>${live()}</div><div class="list">${feedRow('AP', n('Ana Petrovska', 'Ана Петровска'), n('18:02 · just now', '18:02 · штотуку'), true, true)}${feedRow('BT', n('Bojan Trajkovski', 'Бојан Трајковски'), n('17:58 · payment overdue', '17:58 · задоцнето плаќање'), false)}${feedRow('MI', n('Marko Ilievski', 'Марко Илиевски'), n('17:51 · clocked in', '17:51 · пријавен на работа'), true)}</div></div><div class="card g2"><span class="overline muted">${n('In the gym now', 'Сега во салата')}</span><span class="display">43</span><span class="caption muted">${n('of 120 · updates by itself', 'од 120 · се ажурира само')}</span></div></div>`, { banner: `<div class="banner b-neutral">${icon('wifiOff', 18)}<span class="caption grow">${n('Live updates paused, reconnecting… The list refreshes when it is back.', 'Ажурирањата во живо се паузирани, поврзување… Листата се освежува кога ќе се врати.')}</span></div>` });

// ---------- boards ----------
const mobile = [mHome, mInbox, mEmpty, mPrefs, mPushAsk, mClassLive];
const webAll = [wBell, wInbox, wPrefs, wDesk];

export const specs = [
  ['P3 · Mobile · Notifications & live · Iron Peak · Light · English', 'Home (bell with unread count, live occupancy) · Inbox · Inbox empty · Notification settings (locked = always sent, quiet hours) · Push permission prompt · Class detail live spots + reconnecting', GYMS.iron, 'light', 'en', mobile],
  ['P3 · Mobile · Notifications & live · Zen Flow · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.zen, 'dark', 'mk', mobile],
  ['P3 · Web · Notifications & live · Zen Flow · Light · English', 'Bell dropdown · Inbox page · Notification settings (account) · Front desk feed live + reconnecting banner', GYMS.zen, 'light', 'en', webAll],
  ['P3 · Web · Notifications & live · Iron Peak · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', webAll],
];

const p3Css = `
.live{display:inline-flex;align-items:center;gap:6px;font-size:12px;font-weight:600;color:var(--s-txt)}.live::before{content:'';width:8px;height:8px;border-radius:999px;background:var(--s-txt)}
.bell{position:relative}.bell .count{position:absolute;top:-4px;right:-6px;min-width:18px;height:18px;padding:0 5px;border-radius:999px;background:var(--d-solid,#B91C1C);color:#fff;font-size:11px;font-weight:700;display:flex;align-items:center;justify-content:center}
.nrow{display:flex;gap:12px;align-items:flex-start;padding:12px 14px;border-bottom:1px solid var(--bd)}.nrow:last-child{border-bottom:none}.nrow.unread{background:color-mix(in srgb,var(--bp) 6%,transparent)}
.n-ic{width:34px;height:34px;border-radius:10px;display:flex;align-items:center;justify-content:center;flex:none}
.n-dot{width:10px;height:10px;border-radius:999px;background:var(--bp);margin-top:6px;flex:none}
.drop{position:absolute;top:64px;right:24px;width:400px;background:var(--surface);border:1px solid var(--bd);border-radius:14px;box-shadow:0 12px 32px rgba(0,0,0,.18);padding:14px;display:flex;flex-direction:column;gap:10px}
.fresh{animation:none;background:color-mix(in srgb,var(--s-txt) 10%,transparent)}
`;

if (process.argv[1] && /p3\.mjs$/.test(process.argv[1])) {
  const boards = specs.map((s) => board(...s));
  writeFileSync(process.argv[2], page('LiftArena Phase 3 mockups', boards, extraCss + p2Css + p3Css));
  console.log('screens', specs.reduce((a, s) => a + s[5].length, 0), 'on', boards.length, 'boards');
}
