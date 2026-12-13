// Phase 2 (Scheduling) screen mockups, issue #118.
// Usage (from the repo root): node design/mockups/p2.mjs design/mockups/mockups-p2.html
// Builds on the helpers and tokens in gen.mjs and p1.mjs.
import { writeFileSync } from 'node:fs';
import { L, P, icon, qr, badge, btn, avatar, status, tabbar, GYMS, board, page } from './gen.mjs';
import { field, select, tgl, seg, back, chk, ms, web, dialog, tbl, person, chip, settings, extraCss } from './p1.mjs';

Object.assign(P, {
  flame: '<path d="M8.5 14.5A2.5 2.5 0 0 0 11 12c0-1.38-.5-2-1-3-1.072-2.143-.224-4.054 2-6 .5 2.5 2 4.9 4 6.5 2 1.6 3 3.5 3 5.5a7 7 0 1 1-14 0c0-1.153.433-2.294 1-3a2.5 2.5 0 0 0 2.5 2.5z"/>',
  ban: '<circle cx="12" cy="12" r="10"/><path d="m4.9 4.9 14.2 14.2"/>',
  hourglass: '<path d="M5 22h14"/><path d="M5 2h14"/><path d="M17 22v-4.172a2 2 0 0 0-.586-1.414L12 12l-4.414 4.414A2 2 0 0 0 7 17.828V22"/><path d="M7 2v4.172a2 2 0 0 0 .586 1.414L12 12l4.414-4.414A2 2 0 0 0 17 6.172V2"/>',
  swap: '<path d="M8 3 4 7l4 4"/><path d="M4 7h16"/><path d="m16 21 4-4-4-4"/><path d="M20 17H4"/>',
  edit: '<path d="M21.174 6.812a1 1 0 0 0-3.986-3.987L3.842 16.174a2 2 0 0 0-.5.83l-1.321 4.352a.5.5 0 0 0 .623.622l4.353-1.32a2 2 0 0 0 .83-.497z"/><path d="m15 5 4 4"/>',
  door: '<path d="M13 4h3a2 2 0 0 1 2 2v14"/><path d="M2 20h3"/><path d="M13 20h9"/><path d="M10 12v.01"/><path d="M13 4.562v16.157a1 1 0 0 1-1.242.97L5 20V5.562a2 2 0 0 1 1.515-1.94l4-1A2 2 0 0 1 13 4.561Z"/>',
  login: '<path d="M15 3h4a2 2 0 0 1 2 2v14a2 2 0 0 1-2 2h-4"/><polyline points="10 17 15 12 10 7"/><line x1="15" x2="3" y1="12" y2="12"/>',
  space: '<rect width="18" height="18" x="3" y="3" rx="2"/><path d="M3 9h18"/><path d="M9 21V9"/>',
});

// ---------- shared bits ----------
const C = { hiit: '#F59E0B', pilates: '#8B5CF6', yoga: '#10B981', spin: '#3B82F6', cross: '#EF4444', pt: '#64748B', massage: '#EC4899' };
const days7 = () => (L(0, 1) ? ['Пон', 'Вто', 'Сре', 'Чет', 'Пет', 'Саб', 'Нед'] : ['Mon', 'Tue', 'Wed', 'Thu', 'Fri', 'Sat', 'Sun']);
const dayStrip = (on, dots = [0, 2, 4]) => `<div class="days">${days7().map((d, i) => `<div class="day ${i === on ? 'day-on' : ''}"><span class="caption">${d}</span><span class="label">${8 + i}</span>${dots.includes(i) ? '<span class="day-dot"></span>' : ''}</div>`).join('')}</div>`;
const cell = (time, name, meta, b, color, extra = '') => `<div class="cell ${extra}"><span class="cell-bar" style="background:${color}"></span><div class="cell-time label">${time}</div><div class="cell-main"><div class="body-strong ${extra.includes('cancelled') ? 'strike muted' : ''}">${name}</div><div class="caption muted">${meta}</div></div>${b}</div>`;
const sched = (on) => seg([L('Classes', 'Часови'), L('Appointments', 'Термини'), L('Facilities', 'Простории')], on);
const schedHead = () => `<div class="row between"><div class="h heading1">${L('Schedule', 'Распоред')}</div><span class="row g1 label link">${icon('calendar', 18)}${L('My bookings', 'Мои резервации')}</span></div>`;
const info = (ic, t) => `<div class="info-row top">${icon(ic, 18)}<span class="caption secondary grow">${t}</span></div>`;
const lrow = (left, main, sub, right = '') => `<div class="lrow">${left}<div class="grow"><div class="body-strong">${main}</div>${sub ? `<div class="caption muted">${sub}</div>` : ''}</div>${right}</div>`;
const n = (en, mk) => L(en, mk);
const ANA = () => n('Ana Petrovska', 'Ана Петровска');
const MARKO = () => n('Marko Ilievski', 'Марко Илиевски');
const ELENA = () => n('Elena Stojanova', 'Елена Стојанова');
const IVANA = () => n('Ivana Ristova', 'Ивана Ристова');
const JOVAN = () => n('Jovan Petrov', 'Јован Петров');
const BOJAN = () => n('Bojan Trajkovski', 'Бојан Трајковски');
const SARA = () => n('Sara Nikolova', 'Сара Николова');
const DIMITAR = () => n('Dimitar Kostov', 'Димитар Костов');
const GORAN = () => n('Goran Mitrevski', 'Горан Митревски');
const MARIJA = () => n('Marija Jovanovska', 'Марија Јовановска');
const CENTER = () => n('Center', 'Центар');

// ======================================================================
// Member mobile: Schedule tab
// ======================================================================
const mClasses = () => ms(`${schedHead()}${sched(0)}
  <div class="row g2">${chip(n('All locations', 'Сите локации'), false)}${chip(n('All classes', 'Сите часови'), false)}${chip(n('Any trainer', 'Секој тренер'), false)}</div>
  ${dayStrip(2)}
  ${cell('07:00', n('Morning HIIT', 'Утрински HIIT'), n('Studio A · Elena', 'Студио А · Елена'), badge('success', n('Booked', 'Резервирано')), C.hiit)}
  ${cell('09:30', 'Pilates', n('Studio B · Ivana', 'Студио Б · Ивана'), badge('warning', n('3 left', 'уште 3')), C.pilates)}
  ${cell('12:15', n('Yoga', 'Јога'), n('Studio B · Ivana', 'Студио Б · Ивана'), badge('danger', n('Cancelled', 'Откажан')), C.yoga, 'cancelled')}
  ${cell('17:00', 'Spin', n('Studio A · Marko', 'Студио А · Марко'), badge('info', n('Needs 2 more', 'Требаат 2')), C.spin)}
  ${cell('18:00', 'Spin', n('Studio A · Marko', 'Студио А · Марко'), badge('neutral', n('7 left', 'уште 7')), C.spin)}
  ${cell('19:30', 'CrossFit', n('Main floor · Marko', 'Главна сала · Марко'), badge('neutral', n('Full · waitlist', 'Полно · чекање')), C.cross)}`, { tab: 1 });

const classHero = (color, name, when, where) => `<div class="cls-hero" style="--cc:${color}"><span class="overline">${n('Group class', 'Групен час')}</span><div class="h heading1">${name}</div><div class="body secondary">${when}</div><div class="caption muted">${where}</div></div>`;
const trainerLine = (ini, name, sub) => `<div class="row g3">${avatar(ini, 40)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${sub}</div></div>${icon('chevR', 20, 'muted')}</div>`;

const mClassFull = () => ms(`${back(n('Schedule', 'Распоред'))}
  ${classHero(C.cross, 'CrossFit', n('Wed 10 Dec · 19:30–20:30', 'Сре 10 дек. · 19:30–20:30'), n('Main floor · Center', 'Главна сала · Центар'))}
  ${trainerLine('MI', MARKO(), n('Strength · conditioning', 'Сила · кондиција'))}
  <div class="card g2"><div class="row between"><span class="heading3">${n('Full', 'Полно')}</span><span class="caption muted">${n('20 of 20 booked', '20 од 20 резервирани')}</span></div><div class="bar"><span style="width:100%"></span></div>
  <div class="row g2">${icon('users', 16, 'muted')}<span class="caption secondary">${n('3 people on the waitlist', '3 луѓе на листата на чекање')}</span></div></div>
  ${info('tag', n('Uses 1 of your group classes (5 of 8 left this month)', 'Користи 1 групен час (уште 5 од 8 овој месец)'))}
  ${info('check', n("If a spot opens before 17:30, you're booked automatically and we let you know.", 'Ако се ослободи место пред 17:30, автоматски ве резервираме и ве известуваме.'))}
  ${info('clock', n('After 17:30, everyone waiting is told at once and the first to claim the spot gets it.', 'По 17:30 сите што чекаат се известуваат одеднаш, а местото го добива првиот што ќе го побара.'))}`,
  { cta: `<div class="row between"><span class="body secondary">${n("You'd be", 'Ќе бидете')}</span><span class="body-strong">${n('4th in line', '4. на листата')}</span></div>${btn('primary', n('Join the waitlist', 'Стави ме на листата'), 'full')}` });

const mClassBooked = () => ms(`${back(n('Schedule', 'Распоред'))}
  ${classHero(C.spin, 'Spin', n('Wed 10 Dec · 17:00–17:45', 'Сре 10 дек. · 17:00–17:45'), n('Studio A · Center', 'Студио А · Центар'))}
  <div class="row g2">${badge('success', `${icon('check', 14)} ${n("You're booked", 'Резервирано')}`)}</div>
  <div class="banner b-info">${icon('users', 18)}<span class="caption">${n('Needs 2 more people to run. We decide at 15:00; if it doesn\'t run, you get your class back.', 'Требаат уште 2 луѓе за да се одржи. Одлучуваме во 15:00; ако не се одржи, часот ви се враќа.')}</span></div>
  <div class="card g2"><div class="row between"><span class="label">${n('3 booked · at least 5 to run', '3 резервирани · најмалку 5 за да се одржи')}</span><span class="caption muted">${n('of 12', 'од 12')}</span></div>
  <div class="bar min-bar"><span style="width:25%"></span><i style="left:41.6%"></i></div></div>
  ${trainerLine('MI', MARKO(), n('Strength · conditioning', 'Сила · кондиција'))}
  ${info('clock', n('Free cancellation until 15:00 (2 h before). Later it counts as a late cancellation and the class stays used.', 'Бесплатно откажување до 15:00 (2 ч. пред). Подоцна се смета за доцно откажување и часот останува искористен.'))}`,
  { cta: `${btn('danger', n('Cancel booking', 'Откажи резервација'), 'full')}` });

const svcRow = (ic, name, sub, right, dim) => `<div class="lrow ${dim ? 'dim' : ''}"><span class="row-ic">${icon(ic, 20)}</span><div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${sub}</div></div>${right}</div>`;
const mAppointments = () => ms(`${schedHead()}${sched(1)}
  <div class="overline muted">${n('Upcoming', 'Претстојни')}</div>
  <div class="card g2"><div class="row between"><span class="heading3">${n('Personal training', 'Персонален тренинг')}</span>${badge('warning', n('Waiting for Marko', 'Чека Марко'))}</div>
  <div class="body secondary">${n('Thu 11 Dec · 07:00–08:00 · Center', 'Чет 11 дек. · 07:00–08:00 · Центар')}</div><div class="caption muted">${n('Request sent · expires Wed 18:00 if not answered', 'Барањето е испратено · истекува сре 18:00 ако нема одговор')}</div></div>
  <div class="overline muted">${n('Book an appointment', 'Закажи термин')}</div>
  <div class="list">
  ${svcRow('dumbbell', n('Personal training', 'Персонален тренинг'), n('60 min · trainer approves first · 8 of 12 left', '60 мин. · тренерот прво одобрува · уште 8 од 12'), icon('chevR', 20, 'muted'))}
  ${svcRow('user', n('Massage', 'Масажа'), n('30 or 60 min · booked instantly · 1 this month', '30 или 60 мин. · веднаш · 1 овој месец'), icon('chevR', 20, 'muted'))}
  ${svcRow('shield', n('Physiotherapy', 'Физиотерапија'), n('45 min · not in your plan', '45 мин. · не е во вашата понуда'), badge('neutral', n('See offers', 'Понуди')), true)}
  </div>`, { tab: 1 });

const provider = (ini, name, spec, next, sel) => `<div class="pick col g2 ${sel ? 'pick-on' : ''}"><div class="row g3 full-w">${avatar(ini, 48)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${spec}</div></div>${icon('chevR', 20, 'muted')}</div><div class="caption secondary">${next}</div></div>`;
const mProviders = () => ms(`${back(n('Appointments', 'Термини'))}
  <div><div class="h heading1">${n('Personal training', 'Персонален тренинг')}</div><div class="body secondary">${n('60 min · your trainer confirms each request', '60 мин. · тренерот го потврдува секое барање')}</div></div>
  <div class="overline muted">${n('Choose a trainer', 'Изберете тренер')}</div>
  <div class="pick col g3 pick-on"><div class="row g3 full-w">${avatar('MI', 56)}<div class="grow"><div class="heading3">${MARKO()}</div><div class="caption muted">${n('Your semi-personal trainer', 'Ваш полуперсонален тренер')}</div></div></div>
  <div class="body secondary">${n('Strength coach for 8 years. Powerlifting, mobility, coming back after injuries.', 'Тренер по сила 8 години. Пауерлифтинг, мобилност, враќање по повреди.')}</div>
  <div class="row g2 wrap">${chip(n('Strength', 'Сила'))}${chip(n('Mobility', 'Мобилност'))}${chip(n('Rehab', 'Рехабилитација'))}</div>
  <div class="row between full-w"><span class="caption secondary">${n('Next free: Thu 11 Dec, 07:00', 'Прв слободен: чет 11 дек., 07:00')}</span>${btn('primary', n('See times', 'Види термини'), 'sm')}</div></div>
  ${provider('ES', ELENA(), n('Weight loss · HIIT', 'Слабеење · HIIT'), n('Next free: Fri 12 Dec, 08:00', 'Прв слободен: пет 12 дек., 08:00'))}
  ${provider('DV', n('Darko Velkov', 'Дарко Велков'), n('Boxing · conditioning', 'Бокс · кондиција'), n('Next free: Mon 15 Dec, 16:00', 'Прв слободен: пон 15 дек., 16:00'))}`, { tab: 1 });

const slot = (t, s = '') => `<span class="slot ${s}">${t}</span>`;
const mSlots = () => ms(`${back(MARKO())}
  <div class="row g3">${avatar('MI', 48)}<div><div class="h heading2">${n('Personal training', 'Персонален тренинг')}</div><div class="caption muted">${n('with Marko · 60 min · Center', 'со Марко · 60 мин. · Центар')}</div></div></div>
  ${dayStrip(3, [3, 4, 5])}
  <div class="overline muted">${n('Morning', 'Наутро')}</div>
  <div class="slots">${slot('07:00', 'on')}${slot('08:00', 'off')}${slot('09:00')}${slot('10:00', 'off')}</div>
  <div class="overline muted">${n('Afternoon', 'Попладне')}</div>
  <div class="slots">${slot('16:00', 'off')}${slot('17:00')}${slot('18:00', 'off')}${slot('19:00')}</div>
  <div class="caption muted">${n('Times are shown in Skopje time. Taken times are crossed out.', 'Времињата се по скопско време. Зафатените се прецртани.')}</div>`,
  { cta: `<div class="row between"><div><div class="body-strong">${n('Thu 11 Dec · 07:00–08:00', 'Чет 11 дек. · 07:00–08:00')}</div><div class="caption muted">${n('Uses 1 of 8 PT sessions left', 'Користи 1 од преостанатите 8 сесии')}</div></div></div>${btn('primary', n('Send request to Marko', 'Испрати барање до Марко'), 'full')}` });

const mRequested = () => ms(`<div class="col center g4 welcome"><span class="big-ic warn">${icon('hourglass', 40)}</span>
  <div class="h heading1 center-t">${n('Request sent', 'Барањето е испратено')}</div>
  <div class="body secondary center-t">${n("Marko will confirm or decline. If there's no answer by Wed 18:00, the request expires and your session is returned.", 'Марко ќе потврди или одбие. Ако нема одговор до сре 18:00, барањето истекува и сесијата ви се враќа.')}</div>
  <div class="card g2 full-w"><div class="row between"><span class="heading3">${n('Personal training', 'Персонален тренинг')}</span>${badge('warning', n('Requested', 'Побарано'))}</div><div class="body secondary">${n('Thu 11 Dec · 07:00–08:00', 'Чет 11 дек. · 07:00–08:00')}</div><div class="caption muted">${n('with Marko Ilievski · Center', 'со Марко Илиевски · Центар')}</div></div>
  ${btn('primary', n('See my bookings', 'Мои резервации'), 'full')}${btn('ghost', n('Book another', 'Закажи друго'))}</div>`);

const facCard = (ic, name, sub, on) => `<div class="fac ${on ? 'fac-on' : ''}">${icon(ic, 22)}<span class="label">${name}</span><span class="caption muted">${sub}</span></div>`;
const facSlot = (t, free, right, full) => `<div class="lrow"><div class="grow"><div class="body-strong">${t}</div><div class="caption ${full ? 'st-danger' : 'muted'}">${free}</div></div>${right}</div>`;
const mFacilities = () => ms(`${schedHead()}${sched(2)}
  <div class="row g2">${facCard('flame', n('Sauna', 'Сауна'), n('Book a slot', 'Со термин'), true)}${facCard('space', n('Tennis court', 'Тениски терен'), n('Book a slot', 'Со термин'))}${facCard('door', n('Solarium', 'Солариум'), n('Walk in', 'Без термин'))}</div>
  ${dayStrip(2, [2, 5])}
  <div class="row between"><span class="label">${n('Sauna · Center · 45 min', 'Сауна · Центар · 45 мин.')}</span><span class="caption muted">${n('3 of 4 left this month', 'уште 3 од 4 овој месец')}</span></div>
  <div class="list">
  ${facSlot('15:00–15:45', n('2 of 6 free', '2 од 6 слободни'), btn('secondary', n('Book', 'Резервирај'), 'sm'))}
  ${facSlot('16:00–16:45', n('Full', 'Полно'), badge('neutral', n('Full', 'Полно')), true)}
  ${facSlot('17:00–17:45', n("You're booked", 'Резервирано'), badge('success', n('Booked', 'Резервирано')))}
  ${facSlot('18:00–18:45', n('5 of 6 free', '5 од 6 слободни'), btn('secondary', n('Book', 'Резервирај'), 'sm'))}
  </div>
  <div class="banner b-neutral">${icon('info', 18)}<span class="caption">${n('Solarium is walk-in: just scan your code at its door.', 'Солариумот е без термин: само скенирајте го кодот на вратата.')}</span></div>`, { tab: 1 });

const bk = (when, name, sub, b, color) => `<div class="cell"><span class="cell-bar" style="background:${color}"></span><div class="cell-main"><div class="caption muted">${when}</div><div class="body-strong">${name}</div><div class="caption muted">${sub}</div></div>${b}</div>`;
const mMyBookings = () => ms(`${back(n('Schedule', 'Распоред'))}<div class="h heading1">${n('My bookings', 'Мои резервации')}</div>
  ${seg([n('Upcoming', 'Претстојни'), n('Past', 'Минати')], 0)}
  <div class="card claim g2"><div class="row g2">${icon('bell', 18)}<span class="body-strong">${n('A spot opened in CrossFit', 'Се ослободи место на CrossFit')}</span></div><div class="caption secondary">${n('Today 19:30 · first to claim gets it', 'Денес 19:30 · го добива првиот')}</div>${btn('primary', n('Claim the spot', 'Земи го местото'), 'full')}</div>
  ${bk(n('Today · 17:00', 'Денес · 17:00'), 'Spin', n('Studio A · needs 2 more to run', 'Студио А · требаат уште 2'), badge('success', n('Booked', 'Резервирано')), C.spin)}
  ${bk(n('Today · 19:30', 'Денес · 19:30'), 'CrossFit', n('Main floor · Marko', 'Главна сала · Марко'), badge('neutral', n('Waitlist · 2nd', 'Чекање · 2.')), C.cross)}
  ${bk(n('Thu 11 Dec · 07:00', 'Чет 11 дек. · 07:00'), n('Personal training', 'Персонален тренинг'), n('with Marko', 'со Марко'), badge('warning', n('Requested', 'Побарано')), C.pt)}
  ${bk(n('Sat 13 Dec · 17:00', 'Саб 13 дек. · 17:00'), n('Sauna', 'Сауна'), n('Center · 45 min', 'Центар · 45 мин.'), badge('success', n('Booked', 'Резервирано')), C.massage)}`, { tab: 1 });

const mBlocked = () => ms(`${schedHead()}${sched(0)}
  <div class="banner b-danger top">${icon('ban', 18)}<div class="col g1"><span class="body-strong">${n("You can't book classes until Wed 17 Dec", 'Не можете да резервирате часови до сре 17 дек.')}</span><span class="caption">${n('3 no-shows in 30 days (gym rule). If this is a mistake, ask at the front desk.', '3 непојавувања за 30 дена (правило на салата). Ако е грешка, прашајте на рецепција.')}</span></div></div>
  ${dayStrip(2)}
  ${cell('09:30', 'Pilates', n('Studio B · Ivana', 'Студио Б · Ивана'), badge('warning', n('3 left', 'уште 3')), C.pilates)}
  ${cell('17:00', 'Spin', n('Studio A · Marko', 'Студио А · Марко'), badge('info', n('9 left', 'уште 9')), C.spin)}
  ${cell('18:00', 'Spin', n('Studio A · Marko', 'Студио А · Марко'), badge('neutral', n('7 left', 'уште 7')), C.spin)}
  <div class="caption muted">${n('You can still check in at the gym and book appointments and the sauna.', 'Сè уште може да влезете во салата и да закажувате термини и сауна.')}</div>`, { tab: 1 });

// ======================================================================
// Trainer / specialist mobile
// ======================================================================
const clockCard = (inNow) => inNow
  ? `<div class="card clock g2"><div class="row between"><span class="row g2"><span class="live-dot"></span><span class="body-strong">${n('Clocked in at 07:52 · Center', 'Пријавен во 07:52 · Центар')}</span></span></div><div class="caption muted">${n('4 h 31 min so far today', 'Досега 4 ч. 31 мин. денес')}</div>${btn('secondary', `${icon('logout', 18)}${n('Clock out', 'Одјави смена')}`, 'full')}</div>`
  : `<div class="card clock g2"><div class="row between"><span class="body-strong">${n('Not clocked in', 'Не сте пријавени')}</span><span class="caption muted">${n('Your hours today: 10:00–16:00', 'Денес работите: 10:00–16:00')}</span></div>${btn('primary', `${icon('login', 18)}${n('Clock in', 'Пријави смена')}`, 'full')}</div>`;
const tl = (time, body, cls = '') => `<div class="tl ${cls}"><span class="label tl-t">${time}</span><div class="tl-b">${body}</div></div>`;
const tlCard = (color, title, sub, right) => `<div class="cell"><span class="cell-bar" style="background:${color}"></span><div class="cell-main"><div class="body-strong">${title}</div><div class="caption muted">${sub}</div></div>${right}</div>`;

const tToday = () => ms(`<div><div class="h heading1">${n('Today', 'Денес')}</div><div class="caption muted">${n('Wed 10 Dec · Iron Peak', 'Сре 10 дек. · Iron Peak')}</div></div>
  ${clockCard(true)}
  <div class="banner b-warning">${icon('inbox', 18)}<span class="caption grow">${n('2 appointment requests are waiting', '2 барања за термин чекаат')}</span><span class="label link-plain">${n('Open', 'Отвори')}</span></div>
  ${tl('09:30', tlCard(C.pilates, 'Pilates', n('Studio B · 9 of 12 booked', 'Студио Б · 9 од 12'), icon('chevR', 20, 'muted')), 'done')}
  ${tl('11:00', tlCard(C.pt, n('Personal training · Ana', 'Персонален · Ана'), n('60 min · Center', '60 мин. · Центар'), badge('success', n('Confirmed', 'Потврдено'))))}
  ${tl('16:00', tlCard(C.hiit, n('Semi-personal hours', 'Полуперсонални часови'), n('Until 20:00 · 3 of your members are in', 'До 20:00 · 3 ваши членови се внатре'), icon('chevR', 20, 'muted')))}
  ${tl('17:00', `<div class="cell col-cell"><span class="cell-bar" style="background:${C.spin}"></span><div class="row between full-w"><div><div class="body-strong">Spin</div><div class="caption muted">${n('Studio A · 3 of 12 booked', 'Студио А · 3 од 12')}</div></div>${badge('info', n('Needs 2 more', 'Требаат 2'))}</div><div class="row between full-w"><span class="caption muted">${n('Cancelled automatically at 15:00', 'Автоматски се откажува во 15:00')}</span>${btn('secondary', n('Run anyway', 'Одржи сепак'), 'sm')}</div></div>`)}`, { tab: 0, tabKind: 'trainer' });

const rosterRow = (ini, name, sub, state) => lrow(avatar(ini, 40), name, sub, state === 'here' ? `<span class="att on">${icon('check', 16)}${n('Here', 'Тука')}</span>` : state === 'auto' ? `<span class="att on">${icon('check', 16)}${n('Checked in', 'Пријавен')}</span>` : `<span class="att">${n('Mark here', 'Означи')}</span>`);
const tRoster = () => ms(`${back(n('Today', 'Денес'))}
  <div><div class="h heading1">Pilates</div><div class="body secondary">${n('Wed 10 Dec · 09:30–10:30 · Studio B', 'Сре 10 дек. · 09:30–10:30 · Студио Б')}</div></div>
  <div class="stats3"><div><span class="heading2">9/12</span><span class="caption muted">${n('booked', 'резервирани')}</span></div><div><span class="heading2">6</span><span class="caption muted">${n('here', 'тука')}</span></div><div><span class="heading2">0</span><span class="caption muted">${n('waiting', 'чекаат')}</span></div></div>
  <div class="list">
  ${rosterRow('AP', ANA(), n('Checked in at 09:12', 'Пријавена во 09:12'), 'auto')}
  ${rosterRow('SN', SARA(), n('Checked in at 09:20', 'Пријавена во 09:20'), 'auto')}
  ${rosterRow('MJ', MARIJA(), n('Marked by you', 'Означено од вас'), 'here')}
  ${rosterRow('DK', DIMITAR(), n('Not checked in', 'Не е пријавен'), 'none')}
  ${rosterRow('GM', GORAN(), n('Not checked in', 'Не е пријавен'), 'none')}
  </div>
  <div class="caption muted">${n('People who checked in at the gym shortly before class are marked automatically. Anyone still unmarked 30 min after the class becomes a no-show.', 'Тие што се пријавиле во салата пред часот се означуваат автоматски. Кој не е означен 30 мин. по часот се води како непојавен.')}</div>`, { tab: 0, tabKind: 'trainer' });

const tAppt = () => ms(`${back(n('Today', 'Денес'))}
  <div class="col g1"><div class="h heading1">${n('Personal training', 'Персонален тренинг')}</div><div class="row g2"><span class="body secondary">${n('Wed 10 Dec · 11:00–12:00 · Center', 'Сре 10 дек. · 11:00–12:00 · Центар')}</span>${badge('success', n('Confirmed', 'Потврдено'))}</div></div>
  <div class="card g3"><div class="row g3">${avatar('AP', 48)}<div class="grow"><div class="heading3">${ANA()}</div><div class="caption muted">${n('PT 12 sessions · 8 left · until 20 Jan', 'ПТ 12 сесии · уште 8 · до 20 јан.')}</div></div>${icon('chevR', 20, 'muted')}</div>
  <div class="row g2">${badge('success', n('In the gym since 10:48', 'Во салата од 10:48'))}</div></div>
  <div class="card g2"><span class="overline muted">${n('Note from Ana', 'Белешка од Ана')}</span><span class="body">${n('Knee feels better, I want to try squats again.', 'Коленото е подобро, сакам пак да пробам чучњеви.')}</span></div>
  <div class="col g3">${btn('primary', `${icon('check', 18)}${n('Mark as done', 'Означи како завршено')}`, 'full')}${btn('danger', n('Mark as no-show', 'Не се појави'), 'full')}${btn('ghost', n('Cancel appointment', 'Откажи термин'))}</div>
  <div class="caption muted center-t">${n('Cancelling gives Ana her session back and tells her why.', 'Со откажување Ана ја добива сесијата назад и се известува зошто.')}</div>`, { tab: 0, tabKind: 'trainer' });

const memRow = (ini, name, sub, right) => lrow(avatar(ini, 40), name, sub, right);
const tMembers = () => ms(`<div class="h heading1">${n('My members', 'Мои членови')}</div>
  <div class="input">${icon('search', 18, 'muted')}<span class="body muted">${n('Search my members', 'Пребарај мои членови')}</span></div>
  <div class="row g2">${chip(n('All · 14', 'Сите · 14'), true)}${chip(n('Semi-personal · 11', 'Полуперсонален · 11'))}${chip(n('Personal · 3', 'Персонален · 3'))}</div>
  <div class="overline muted">${n('In the gym now · 3', 'Сега во салата · 3')}</div>
  <div class="list">
  ${memRow('AP', ANA(), n('Semi-personal + PT · in since 17:52', 'Полуперс. + ПТ · внатре од 17:52'), `<span class="live-dot"></span>`)}
  ${memRow('BT', BOJAN(), n('Personal · in since 18:10', 'Персонален · внатре од 18:10'), `<span class="live-dot"></span>`)}
  ${memRow('SN', SARA(), n('Semi-personal · in since 18:20', 'Полуперсонален · внатре од 18:20'), `<span class="live-dot"></span>`)}
  </div>
  <div class="overline muted">${n('Everyone else', 'Останати')}</div>
  <div class="list">
  ${memRow('DK', DIMITAR(), n('Last visit 2 days ago', 'Последна посета пред 2 дена'), icon('chevR', 20, 'muted'))}
  ${memRow('MJ', MARIJA(), n('Switches to you on 1 Jan', 'Преминува кај вас на 1 јан.'), badge('info', n('From 1 Jan', 'Од 1 јан.')))}
  ${memRow('PS', n('Petar Stefanovski', 'Петар Стефановски'), n('Moves to Elena on 1 Jan', 'Оди кај Елена на 1 јан.'), badge('neutral', n('Until 31 Dec', 'До 31 дек.')))}
  </div>`, { tab: 1, tabKind: 'trainer' });

const tMember = () => ms(`${back(n('My members', 'Мои членови'))}
  <div class="row g4">${avatar('AP', 64)}<div><div class="h heading1">${ANA()}</div><div class="caption muted">${n('Your member since March · 11 visits this month', 'Ваша членка од март · 11 посети овој месец')}</div><div class="row g2 mt4">${badge('success', n('In the gym now', 'Сега во салата'))}</div></div></div>
  <div class="card g3"><span class="overline muted">${n('Plans', 'Понуди')}</span>
  <div class="row between"><div><div class="body-strong">${n('Monthly with trainer', 'Месечна со тренер')}</div><div class="caption muted">${n('Semi-personal with you · renews 31 Dec', 'Полуперсонален со вас · се обновува 31 дек.')}</div></div>${badge('success', n('Active', 'Активна'))}</div>
  <div class="row between"><div><div class="body-strong">${n('PT 12 sessions', 'ПТ 12 сесии')}</div><div class="caption muted">${n('8 of 12 left · until 20 Jan', 'уште 8 од 12 · до 20 јан.')}</div></div>${badge('success', n('Active', 'Активна'))}</div></div>
  <div class="card g2"><span class="overline muted">${n('Next with you', 'Следно со вас')}</span><div class="row between"><span class="body">${n('Thu 11 Dec · 07:00 · Personal training', 'Чет 11 дек. · 07:00 · Персонален')}</span>${badge('warning', n('Requested', 'Побарано'))}</div></div>
  <div class="card g2"><div class="row between"><span class="overline muted">${n('Staff notes', 'Белешки на персоналот')}</span>${icon('edit', 18, 'muted')}</div><span class="body">${n('Knee surgery in 2024: no deep squats without warm-up.', 'Операција на колено 2024: без длабоки чучњеви без загревање.')}</span></div>
  <div class="dashed col g1 center"><span class="label secondary">${n('Workout history and logging', 'Историја и запис на тренинзи')}</span><span class="caption muted">${n('Coming with workout logging', 'Доаѓа со записот на тренинзи')}</span></div>`, { tab: 1, tabKind: 'trainer' });

const req = (ini, name, what, when, plan, exp, warn) => `<div class="card g3"><div class="row g3">${avatar(ini, 40)}<div class="grow"><div class="body-strong">${name}</div><div class="caption muted">${plan}</div></div>${badge(warn ? 'warning' : 'neutral', exp)}</div>
  <div class="col g1"><span class="body">${what}</span><span class="body-strong">${when}</span></div><div class="row g3">${btn('secondary', n('Decline', 'Одбиј'), 'grow-btn')}${btn('primary', n('Approve', 'Одобри'), 'grow-btn')}</div></div>`;
const tRequests = () => ms(`<div class="row g2"><div class="h heading1">${n('Requests', 'Барања')}</div>${badge('brand', '2')}</div>
  ${req('BT', BOJAN(), n('Personal training · 60 min', 'Персонален тренинг · 60 мин.'), n('Thu 11 Dec · 07:00–08:00', 'Чет 11 дек. · 07:00–08:00'), n('PT 12 sessions · 4 left', 'ПТ 12 сесии · уште 4'), n('3 h left', 'уште 3 ч.'), true)}
  ${req('SN', SARA(), n('Personal training · 60 min', 'Персонален тренинг · 60 мин.'), n('Fri 12 Dec · 18:00–19:00', 'Пет 12 дек. · 18:00–19:00'), n('PT unlimited · max 3 a week', 'ПТ неограничено · макс. 3 неделно'), n('22 h left', 'уште 22 ч.'))}
  <div class="caption muted">${n('A request you don\'t answer expires after 24 h, or at its start time if that comes first. The member gets the session back.', 'Барање без одговор истекува по 24 ч., или на почетокот на терминот ако е порано. Членот ја добива сесијата назад.')}</div>`, { tab: 3, tabKind: 'trainer' });

const avail = (d, chips) => `<div class="row between srow"><span class="label w64">${d}</span><div class="row g2 wrap grow">${chips}</div></div>`;
const tProfile = () => ms(`<div class="row g4">${avatar('MI', 64)}<div class="grow"><div class="h heading1">${MARKO()}</div><div class="caption muted">${n('Trainer · Iron Peak', 'Тренер · Iron Peak')}</div></div>${icon('edit', 20, 'muted')}</div>
  <div class="col g2">${seg([n('Staff view', 'Персонал'), n('Member view', 'Член')], 0)}<span class="caption muted">${n('You also train here as a member.', 'Тука тренирате и како член.')}</span></div>
  <div class="card g2"><span class="overline muted">${n('Public profile', 'Јавен профил')}</span><span class="body">${n('Strength coach for 8 years. Powerlifting, mobility, coming back after injuries.', 'Тренер по сила 8 години. Пауерлифтинг, мобилност, враќање по повреди.')}</span>
  <div class="row g2 wrap">${chip(n('Strength', 'Сила'))}${chip(n('Mobility', 'Мобилност'))}${chip(n('Rehab', 'Рехабилитација'))}</div>
  <div class="row between srow"><span class="body">${n('Members can book me', 'Членовите може да ме закажат')}</span>${tgl(true)}</div></div>
  <div class="card g1"><span class="overline muted">${n('Services I offer', 'Услуги што ги нудам')}</span>
  <div class="row between srow"><span class="body">${n('Personal training', 'Персонален тренинг')}</span><span class="caption muted">${n('60 min · I approve', '60 мин. · одобрувам')}</span></div>
  <div class="row between srow"><span class="body">${n('Semi-personal', 'Полуперсонален')}</span><span class="caption muted">${n('12 of 15 clients', '12 од 15 клиенти')}</span></div></div>
  <div class="card g1"><div class="row between"><span class="overline muted">${n('My availability', 'Мое работно време')}</span><span class="label link">${n('Edit', 'Уреди')}</span></div>
  ${avail(n('Mon–Fri', 'Пон–Пет'), `${chip('07:00–12:00')}${chip('16:00–20:00')}`)}${avail(n('Sat', 'Саб'), `${chip(n('09:00–13:00 · East', '09:00–13:00 · Исток'))}`)}</div>`, { tab: 4, tabKind: 'trainer' });

const dayAvail = (d, chips, off) => `<div class="card g2 tight"><div class="row between"><span class="body-strong">${d}</span>${off ? `<span class="caption muted">${n('Not working', 'Не работам')}</span>` : `<span class="label link row g1">${icon('plus', 16)}${n('Add hours', 'Додај')}</span>`}</div>${chips ? `<div class="row g2 wrap">${chips}</div>` : ''}</div>`;
const hc = (t) => `<span class="chip chip-x">${t}${icon('x', 14)}</span>`;
const tAvailability = () => ms(`${back(n('Profile', 'Профил'))}
  <div><div class="h heading1">${n('My availability', 'Мое работно време')}</div><div class="caption muted">${n('Members can book appointments only inside these hours.', 'Членовите закажуваат термини само во овие часови.')}</div></div>
  ${seg([CENTER(), n('East', 'Исток')], 0)}
  ${dayAvail(n('Monday', 'Понеделник'), `${hc('07:00–12:00')}${hc('16:00–20:00')}`)}
  ${dayAvail(n('Tuesday', 'Вторник'), `${hc('07:00–12:00')}${hc('16:00–20:00')}`)}
  ${dayAvail(n('Wednesday', 'Среда'), `${hc('07:00–12:00')}${hc('16:00–20:00')}`)}
  ${dayAvail(n('Saturday', 'Сабота'), '', true)}
  <div class="caption muted">${n('Classes you teach are taken out of these hours automatically.', 'Часовите што ги водите автоматски се вадат од овие часови.')}</div>`,
  { cta: `${btn('primary', n('Save availability', 'Зачувај'), 'full')}` });

const tClock = (g) => ms(`<div class="col center g1"><div class="h heading1">${n('Check-in', 'Пријава')}</div><div class="caption muted">${g.name} · ${CENTER()}</div></div>
  ${seg([n('Enter the gym', 'Влез'), n('Clock in / out', 'Смена')], 1)}
  <div class="qr-card self-c">${qr(200)}<span class="caption" style="color:#52525B">${n('Clock-out code · new code in 18 s', 'Код за одјава · нов за 18 сек.')}</span></div>
  <div class="row g2 center">${badge('success', n('Clocked in since 07:52', 'Пријавен од 07:52'))}</div>
  <div class="card g2"><div class="row between"><span class="overline muted">${n('This week', 'Оваа недела')}</span><span class="body-strong">${n('22 h 00 min', '22 ч. 00 мин.')}</span></div>
  <div class="week">${[[n('Mon', 'Пон'), 8.5], [n('Tue', 'Вто'), 9], [n('Wed', 'Сре'), 4.5], [n('Thu', 'Чет'), 0], [n('Fri', 'Пет'), 0], [n('Sat', 'Саб'), 0]].map(([d, h]) => `<div class="wk"><span class="wk-bar"><i style="height:${(h / 10) * 100}%"></i></span><span class="caption muted">${d}</span></div>`).join('')}</div></div>`, { tab: 2, tabKind: 'trainer' });

// specialist: same tabs without "My members"
const specTabs = (active) => {
  const items = [['clock', n('Today', 'Денес')], ['qr', n('Check-in', 'Пријава')], ['inbox', n('Requests', 'Барања')], ['user', n('Profile', 'Профил')]];
  return `<nav class="tabbar">${items.map(([ic, label], i) => i === 1
    ? `<div class="tab"><span class="tab-qr">${icon('qr', 26)}</span><span class="tab-l strong">${label}</span></div>`
    : `<div class="tab ${active === i ? 'on' : ''}">${icon(ic, 24)}<span class="tab-l">${label}</span></div>`).join('')}</nav>`;
};
const sToday = () => `<div class="screen mobile">${status()}<div class="m-content">
  <div><div class="h heading1">${n('Today', 'Денес')}</div><div class="caption muted">${n('Wed 10 Dec · Jovan · massage therapist', 'Сре 10 дек. · Јован · масер')}</div></div>
  ${clockCard(false)}
  ${tl('10:00', tlCard(C.massage, n('Massage · Ana', 'Масажа · Ана'), n('60 min · Room 2', '60 мин. · Соба 2'), badge('success', n('Confirmed', 'Потврдено'))))}
  ${tl('11:30', `<div class="free">${n('Free until 13:00', 'Слободно до 13:00')}</div>`)}
  ${tl('13:00', tlCard(C.massage, n('Massage · Sara', 'Масажа · Сара'), n('30 min · Room 2', '30 мин. · Соба 2'), badge('success', n('Confirmed', 'Потврдено'))))}
  ${tl('14:00', tlCard(C.massage, n('Massage · Bojan', 'Масажа · Бојан'), n('60 min · booked 10 min ago', '60 мин. · закажано пред 10 мин.'), badge('info', n('New', 'Ново'))))}
  <div class="caption muted">${n('Massage is booked instantly, so there is nothing to approve. Specialists have no "My members" tab.', 'Масажата се закажува веднаш, нема што да се одобрува. Специјалистите немаат „Мои членови“.')}</div>
  </div>${specTabs(0)}</div>`;

// ======================================================================
// Web dashboard
// ======================================================================
const schedTabs = (on) => `<div class="utabs">${[n('Week calendar', 'Неделен календар'), n('Class schedules', 'Распореди'), n('Appointments', 'Термини'), n('Facilities', 'Простории')].map((t, i) => `<span class="${i === on ? 'ut-on' : ''}">${t}</span>`).join('')}</div>`;
const H0 = 7, HH = 40;
const hours = (from, to) => Array.from({ length: to - from }, (_, i) => from + i);
const block = (col, start, dur, color, title, sub, o = {}) => dur < 1
  ? `<div class="blk short ${o.cls || ''}" style="grid-column:${col + 2};top:${(start - H0) * HH + 1}px;height:${dur * HH - 3}px;--cc:${color}"><div class="label ${o.cls === 'cancel' ? 'strike' : ''}">${title} <span class="caption">${sub}</span></div>${o.tag || ''}</div>`
  : `<div class="blk ${o.cls || ''}" style="grid-column:${col + 2};top:${(start - H0) * HH + 1}px;height:${dur * HH - 3}px;--cc:${color}"><div class="label ${o.cls === 'cancel' ? 'strike' : ''}">${title}</div><div class="caption">${sub}</div>${o.tag || ''}</div>`;
function calGrid(cols, blocks, o = {}) {
  const hs = hours(H0, 22);
  return `<div class="cal" style="--cols:${cols.length}"><div class="cal-head"><span></span>${cols.map((c, i) => `<span class="${o.today === i ? 'today' : ''}">${c}</span>`).join('')}</div>
  <div class="cal-body" style="height:${hs.length * HH}px">${hs.map((h, i) => `<span class="hr caption muted" style="top:${i * HH}px">${String(h).padStart(2, '0')}:00</span><span class="hl" style="top:${i * HH}px"></span>`).join('')}
  ${cols.map((_, i) => `<span class="col-bg ${o.today === i ? 'today' : ''}" style="left:calc(56px + (100% - 56px) / ${cols.length} * ${i});width:calc((100% - 56px) / ${cols.length})"></span>`).join('')}
  ${(o.off || []).map(([c, s, d]) => `<span class="cal-off" style="left:calc(56px + (100% - 56px) / ${cols.length} * ${c});width:calc((100% - 56px) / ${cols.length});top:${(s - H0) * HH}px;height:${d * HH}px"></span>`).join('')}
  <div class="blk-layer" style="grid-template-columns:56px repeat(${cols.length},1fr)">${blocks.join('')}</div>
  ${o.now ? `<span class="now" style="top:${(o.now - H0) * HH}px;left:calc(56px + (100% - 56px) / ${cols.length} * ${o.today});width:calc((100% - 56px) / ${cols.length})"></span>` : ''}</div></div>`;
}
const weekCols = () => days7().map((d, i) => `${d} ${8 + i}`);

const wCalendar = (g) => web(g, 3, n('Schedule', 'Распоред'), `${schedTabs(0)}
  <div class="row between"><div class="row g3"><span class="iconbtn">${icon('chevL', 18)}</span><span class="heading3">${n('8–14 Dec', '8–14 дек.')}</span><span class="iconbtn">${icon('chevR', 18)}</span>${btn('secondary', n('Today', 'Денес'), 'sm')}</div>
  <div class="row g2">${chip(n('Studio A', 'Студио А'), true)}${chip(n('Studio B', 'Студио Б'))}${chip(n('Main floor', 'Главна сала'))}${chip(n('Sauna', 'Сауна'))}</div>
  ${btn('primary', `${icon('plus', 18)}${n('New class', 'Нов час')}`, 'sm')}</div>
  ${calGrid(weekCols(), [
    block(0, 7, 1, C.hiit, n('Morning HIIT', 'Утрински HIIT'), n('Elena · 14/16', 'Елена · 14/16')),
    block(2, 7, 1, C.hiit, n('Morning HIIT', 'Утрински HIIT'), n('Elena · 16/16', 'Елена · 16/16')),
    block(4, 7, 1, C.hiit, n('Morning HIIT', 'Утрински HIIT'), n('Elena · 9/16', 'Елена · 9/16')),
    block(1, 9.5, 1, C.yoga, n('Yoga', 'Јога'), n('Ivana · 8/12', 'Ивана · 8/12')),
    block(3, 9.5, 1, C.yoga, n('Yoga', 'Јога'), n('Ivana · cancelled', 'Ивана · откажан'), { cls: 'cancel' }),
    block(0, 17, 0.75, C.spin, 'Spin', n('Marko · 11/12', 'Марко · 11/12')),
    block(2, 17, 0.75, C.spin, 'Spin', n('Marko · 3/12', 'Марко · 3/12'), { cls: 'warn', tag: `<span class="blk-tag">${icon('users', 12)}${n('needs 2', 'треба 2')}</span>` }),
    block(4, 17, 0.75, C.spin, 'Spin', n('Marko · 6/12', 'Марко · 6/12')),
    block(0, 18, 0.75, C.spin, 'Spin', n('Marko · 12/12', 'Марко · 12/12')),
    block(2, 18, 0.75, C.spin, 'Spin', n('Marko · 5/12', 'Марко · 5/12')),
    block(4, 18, 0.75, C.spin, 'Spin', n('Marko · 12/12', 'Марко · 12/12')),
    block(1, 19, 1, C.pilates, 'Pilates', n('Ivana · 10/12', 'Ивана · 10/12')),
    block(3, 19, 1, C.pilates, 'Pilates', n('Ivana · 12/12 · +2 waiting', 'Ивана · 12/12 · +2 чекаат')),
    block(5, 10, 1.5, C.cross, n('Weekend bootcamp', 'Викенд камп'), n('Marko · 7/12', 'Марко · 7/12')),
  ], { today: 2, now: 16.3 })}`, { bcls: 'tight-body' });

const wSchedules = (g) => web(g, 3, n('Schedule', 'Распоред'), `${schedTabs(1)}
  <div class="ofb">
  <div class="card">${tbl([n('Class', 'Час'), n('Days', 'Денови'), n('Time', 'Време'), n('Space', 'Простор'), n('Trainer', 'Тренер'), n('Spots', 'Места'), n('Runs', 'Важи')], [
    [`<span class="row g2"><span class="sw" style="background:${C.spin}"></span><span class="body-strong">Spin</span></span>`, n('Mon, Wed, Fri', 'Пон, Сре, Пет'), '17:00 · 45′', n('Studio A', 'Студио А'), n('Marko', 'Марко'), n('12 · min 5', '12 · мин. 5'), n('from 1 Sep', 'од 1 сеп.')],
    [`<span class="row g2"><span class="sw" style="background:${C.spin}"></span><span class="body-strong">Spin</span></span>`, n('Mon, Wed, Fri', 'Пон, Сре, Пет'), '18:00 · 45′', n('Studio A', 'Студио А'), n('Marko', 'Марко'), n('12 · min 5', '12 · мин. 5'), n('from 1 Sep', 'од 1 сеп.')],
    [`<span class="row g2"><span class="sw" style="background:${C.hiit}"></span><span class="body-strong">${n('Morning HIIT', 'Утрински HIIT')}</span></span>`, n('Mon, Wed, Fri', 'Пон, Сре, Пет'), '07:00 · 60′', n('Studio A', 'Студио А'), n('Elena', 'Елена'), '16', n('from 1 Sep', 'од 1 сеп.')],
    [`<span class="row g2"><span class="sw" style="background:${C.yoga}"></span><span class="body-strong">${n('Yoga', 'Јога')}</span></span>`, n('Tue, Thu', 'Вто, Чет'), '09:30 · 60′', n('Studio A', 'Студио А'), n('Ivana', 'Ивана'), '12', n('until 31 Dec', 'до 31 дек.')],
    [`<span class="row g2"><span class="sw" style="background:${C.pilates}"></span><span class="body-strong">Pilates</span></span>`, n('Tue, Thu', 'Вто, Чет'), '19:00 · 60′', n('Studio A', 'Студио А'), n('Ivana', 'Ивана'), n('12 · min 4', '12 · мин. 4'), n('from 1 Sep', 'од 1 сеп.')],
    [`<span class="row g2"><span class="sw" style="background:${C.cross}"></span><span class="body-strong">CrossFit</span></span>`, n('Mon–Fri', 'Пон–Пет'), '19:30 · 60′', n('Main floor', 'Главна сала'), n('Marko', 'Марко'), '20', n('from 1 Oct', 'од 1 окт.')]])}</div>
  <div class="card g3"><div class="row between"><span class="heading2">${n('New recurring class', 'Нов повторлив час')}</span>${icon('x', 20, 'muted')}</div>
  ${select(n('Class type', 'Вид на час'), 'Pilates')}
  <div class="grid2">${select(n('Space', 'Простор'), n('Studio A', 'Студио А'))}${select(n('Trainer', 'Тренер'), n('Ivana Ristova', 'Ивана Ристова'))}</div>
  <div class="col g2"><span class="label">${n('Days', 'Денови')}</span><div class="row g1 daychips">${days7().map((d, i) => chip(d, [0, 2].includes(i))).join('')}</div></div>
  <div class="grid2">${field(n('Starts at', 'Почнува во'), '09:30', { state: 'error' })}${field(n('Duration', 'Траење'), n('60 min', '60 мин.'))}</div>
  <div class="banner b-danger top">${icon('alert', 18)}<span class="caption">${n('Studio A is taken on Wednesdays 09:00–10:00 by Yoga. Choose another time or space.', 'Студио А е зафатено среда 09:00–10:00 (Јога). Изберете друго време или простор.')}</span></div>
  <div class="grid2">${field(n('Spots', 'Места'), '12', { help: n('From the space', 'Од просторот') })}${field(n('Minimum to run', 'Минимум за одржување'), '4', { help: n('Checked 2 h before', 'Се проверува 2 ч. пред') })}</div>
  <div class="grid2">${field(n('First day', 'Прв ден'), '15.12.2025')}${field(n('Last day', 'Последен ден'), n('No end', 'Без крај'), { ph: true })}</div>
  <div class="row between"><span class="caption muted">${n('Sessions are created 4 weeks ahead.', 'Часовите се создаваат 4 недели однапред.')}</span><div class="row g2">${btn('ghost', n('Cancel', 'Откажи'))}${btn('primary', n('Create', 'Креирај'))}</div></div></div>
  </div>`);

const st = (s) => ({ booked: badge('neutral', n('Booked', 'Резервирано')), here: badge('success', n('Attended', 'Присутен')), late: badge('warning', n('Late cancel', 'Доцно откажано')), wait: badge('info', n('Waiting', 'Чека')) }[s]);
const wSession = (g) => web(g, 3, n('Schedule', 'Распоред'), `${back(n('Week calendar', 'Неделен календар'))}
  <div class="row between"><div class="col g1"><div class="row g3"><span class="sw lg" style="background:${C.cross}"></span><span class="h heading1">CrossFit</span>${badge('neutral', n('Scheduled', 'Закажан'))}</div><span class="body secondary">${n('Wed 10 Dec · 19:30–20:30 · Main floor · Center · from the Mon–Fri 19:30 schedule', 'Сре 10 дек. · 19:30–20:30 · Главна сала · Центар · од распоредот Пон–Пет 19:30')}</span></div>
  <div class="row g2">${btn('secondary', `${icon('swap', 18)}${n('Change trainer', 'Смени тренер')}`)}${btn('secondary', `${icon('plus', 18)}${n('Add member', 'Додај член')}`)}${btn('danger', n('Cancel this session', 'Откажи го часот'))}</div></div>
  <div class="kpis">
   <div class="card kpi"><span class="caption muted">${n('Booked', 'Резервирани')}</span><span class="display">20/20</span><span class="caption muted">${n('Full', 'Полно')}</span></div>
   <div class="card kpi"><span class="caption muted">${n('Waitlist', 'Листа на чекање')}</span><span class="display">3</span><span class="caption muted">${n('Auto-booked until 17:30', 'Автоматски до 17:30')}</span></div>
   <div class="card kpi"><span class="caption muted">${n('Minimum to run', 'Минимум')}</span><span class="display">5</span><span class="caption st-success">${n('Reached', 'Достигнат')}</span></div>
   <div class="card kpi"><span class="caption muted">${n('Trainer', 'Тренер')}</span><div class="row g2 mt4">${avatar('MI', 32)}<span class="body-strong">${MARKO()}</span></div></div></div>
  <div class="two"><div class="card">${tbl([n('Member', 'Член'), n('Booked', 'Резервирал'), n('Uses', 'Користи'), n('Status', 'Статус'), ''], [
    [person('AP', ANA()), n('8 Dec 12:04', '8 дек. 12:04'), n('Premium · class 3 of 8', 'Премиум · час 3 од 8'), st('booked'), icon('more', 18, 'muted')],
    [person('BT', BOJAN()), n('8 Dec 18:40', '8 дек. 18:40'), n('Monthly + classes', 'Месечна + часови'), st('booked'), icon('more', 18, 'muted')],
    [person('SN', SARA()), n('9 Dec 07:15', '9 дек. 07:15'), n('Premium · class 6 of 8', 'Премиум · час 6 од 8'), st('booked'), icon('more', 18, 'muted')],
    [person('DK', DIMITAR()), n('9 Dec 09:02', '9 дек. 09:02'), n('Class pack 10', 'Пакет 10 часа'), st('late'), icon('more', 18, 'muted')],
    [person('MJ', MARIJA()), n('9 Dec 20:11', '9 дек. 20:11'), n('Premium · class 1 of 8', 'Премиум · час 1 од 8'), st('booked'), icon('more', 18, 'muted')]])}
   <span class="caption muted pager">${n('Showing 5 of 20 · Download list', 'Прикажани 5 од 20 · Преземи листа')}</span></div>
   <div class="card g3"><span class="heading2">${n('Waitlist', 'Листа на чекање')}</span>
   <div class="list">${lrow(`<span class="label w24">1</span>`, GORAN(), n('Since 9 Dec 21:30', 'Од 9 дек. 21:30'), st('wait'))}${lrow(`<span class="label w24">2</span>`, ANA(), n('Since 10 Dec 08:10', 'Од 10 дек. 08:10'), st('wait'))}${lrow(`<span class="label w24">3</span>`, n('Petar Stefanovski', 'Петар Стефановски'), n('Since 10 Dec 11:45', 'Од 10 дек. 11:45'), st('wait'))}</div>
   <span class="caption muted">${n('A freed spot goes to number 1 automatically until 17:30, then everyone waiting is told and the first to claim it gets it.', 'Ослободено место автоматски оди на бр. 1 до 17:30, потоа сите се известуваат и го добива првиот.')}</span></div></div>`);

const providers = () => [MARKO(), ELENA(), JOVAN()];
const wAppointments = (g) => web(g, 3, n('Schedule', 'Распоред'), `${schedTabs(2)}
  <div class="row between"><div class="row g3"><span class="iconbtn">${icon('chevL', 18)}</span><span class="heading3">${n('Wednesday, 10 Dec', 'Среда, 10 дек.')}</span><span class="iconbtn">${icon('chevR', 18)}</span></div>
  <div class="row g2">${chip(n('All services', 'Сите услуги'), true)}${chip(n('Personal training', 'Персонален тренинг'))}${chip(n('Massage', 'Масажа'))}</div>${btn('primary', `${icon('plus', 18)}${n('Book for a member', 'Закажи за член')}`, 'sm')}</div>
  <div class="ap-wrap">${calGrid(providers().map((p, i) => `${p} <em>${[n('Trainer', 'Тренер'), n('Trainer', 'Тренер'), n('Massage', 'Масажа')][i]}</em>`), [
    block(0, 7, 1, C.pt, n('PT · Bojan', 'ПТ · Бојан'), n('Requested · 3 h left', 'Побарано · уште 3 ч.'), { cls: 'req' }),
    block(0, 9.5, 1, '#A1A1AA', n('Class: Pilates', 'Час: Пилатес'), n('Studio B', 'Студио Б'), { cls: 'cls' }),
    block(0, 11, 1, C.pt, n('PT · Ana', 'ПТ · Ана'), n('Confirmed', 'Потврдено')),
    block(0, 17, 0.75, '#A1A1AA', n('Class: Spin', 'Час: Spin'), n('Studio A', 'Студио А'), { cls: 'cls' }),
    block(1, 8, 1, C.pt, n('PT · Dimitar', 'ПТ · Димитар'), n('Done', 'Завршено')),
    block(1, 15, 1, C.pt, n('PT · Goran', 'ПТ · Горан'), n('No-show', 'Не се појави'), { cls: 'noshow' }),
    block(1, 18, 1, C.pt, n('PT · Sara', 'ПТ · Сара'), n('Requested · 22 h left', 'Побарано · уште 22 ч.'), { cls: 'req' }),
    block(2, 10, 1, C.massage, n('Massage · Ana', 'Масажа · Ана'), n('Confirmed · 60 min', 'Потврдено · 60 мин.')),
    block(2, 13, 0.5, C.massage, n('Massage · Sara', 'Масажа · Сара'), n('30 min', '30 мин.')),
    block(2, 14, 1, C.massage, n('Massage · Bojan', 'Масажа · Бојан'), n('Confirmed', 'Потврдено')),
  ], { off: [[0, 12, 4], [0, 20, 2], [1, 7, 1], [1, 12, 3], [1, 19, 3], [2, 7, 3], [2, 16, 6]] })}
  <div class="card g3"><span class="heading2">${n('Waiting for approval', 'Чекаат одобрување')}</span>
  ${[[BOJAN(), n('PT with Marko · Wed 07:00', 'ПТ со Марко · сре 07:00'), n('3 h left', 'уште 3 ч.')], [SARA(), n('PT with Elena · Wed 18:00', 'ПТ со Елена · сре 18:00'), n('22 h left', 'уште 22 ч.')]].map(([who, what, left]) => `<div class="col g2 srow"><div class="row between"><span class="body-strong">${who}</span>${badge('warning', left)}</div><span class="caption muted">${what}</span><div class="row g2">${btn('secondary', n('Decline', 'Одбиј'), 'sm')}${btn('primary', n('Approve', 'Одобри'), 'sm')}</div></div>`).join('')}
  <span class="caption muted">${n('Grey areas: outside the provider\'s hours. Classes they teach block appointments.', 'Сиво: надвор од работното време. Часовите што ги водат ги блокираат термините.')}</span></div></div>`, { bcls: 'tight-body' });

const capBar = (b, c) => `<div class="row g2"><div class="bar thin w120"><span style="width:${(b / c) * 100}%"></span></div><span class="caption muted">${b}/${c}</span></div>`;
const avs = (list) => `<div class="avs">${list.map((i) => avatar(i, 28)).join('')}</div>`;
const wFacilities = (g) => web(g, 3, n('Schedule', 'Распоред'), `${schedTabs(3)}
  <div class="row between"><div class="row g3"><span class="iconbtn">${icon('chevL', 18)}</span><span class="heading3">${n('Wednesday, 10 Dec', 'Среда, 10 дек.')}</span><span class="iconbtn">${icon('chevR', 18)}</span></div>
  <div class="row g2">${chip(n('Sauna', 'Сауна'), true)}${chip(n('Tennis court', 'Тениски терен'))}${chip(n('Solarium · walk-in', 'Солариум · без термин'))}</div>${btn('primary', `${icon('plus', 18)}${n('Record walk-in', 'Евидентирај влез')}`, 'sm')}</div>
  <div class="two"><div class="card">${tbl([n('Slot', 'Термин'), n('Booked', 'Резервирано'), n('Who', 'Кој'), n('At the door', 'На вратата'), ''], [
    ['<span class="body-strong">14:00–14:45</span>', capBar(1, 6), avs(['DK']), badge('success', n('1 in', '1 влезе')), btn('secondary', n('Book', 'Резервирај'), 'sm')],
    ['<span class="body-strong">15:00–15:45</span>', capBar(4, 6), avs(['AP', 'SN', 'BT', 'MJ']), badge('neutral', n('Not started', 'Не почнал')), btn('secondary', n('Book', 'Резервирај'), 'sm')],
    ['<span class="body-strong">16:00–16:45</span>', capBar(6, 6), avs(['GM', 'PS', 'EK', 'IR', 'TT', 'VN']), badge('neutral', n('Not started', 'Не почнал')), badge('neutral', n('Full', 'Полно'))],
    ['<span class="body-strong">17:00–17:45</span>', capBar(2, 6), avs(['AP', 'KD']), badge('neutral', n('Not started', 'Не почнал')), btn('secondary', n('Book', 'Резервирај'), 'sm')],
    ['<span class="body-strong">18:00–18:45</span>', capBar(1, 6), avs(['LM']), badge('neutral', n('Not started', 'Не почнал')), btn('secondary', n('Book', 'Резервирај'), 'sm')]])}</div>
  <div class="col g4"><div class="card g2"><span class="heading2">${n('Sauna · Center', 'Сауна · Центар')}</span><span class="body secondary">${n('6 people · 45-minute slots · members book ahead', '6 луѓе · термини од 45 мин. · се резервира однапред')}</span>
   <div class="row g2">${icon('tablet', 18, 'muted')}<span class="caption secondary">${n('Kiosk at the sauna door: online', 'Киоск на вратата на сауната: активен')}</span><span class="live-dot"></span></div></div>
   <div class="card g2"><div class="row between"><span class="heading2">${n('Solarium today', 'Солариум денес')}</span>${badge('neutral', n('Walk-in', 'Без термин'))}</div><span class="display">6</span><span class="caption muted">${n('visits · last at 13:40 by Sara Nikolova (kiosk)', 'посети · последна во 13:40, Сара Николова (киоск)')}</span></div></div></div>`);

const catTabs = (on) => `<div class="utabs">${[n('Services', 'Услуги'), n('Offers', 'Понуди'), n('Class types', 'Видови часови'), n('Promo codes', 'Промо-кодови')].map((t, i) => `<span class="${i === on ? 'ut-on' : ''}">${t}</span>`).join('')}</div>`;
const ctCard = (color, name, svc, meta, inactive) => `<div class="card g2 ${inactive ? 'dim' : ''}"><div class="ct-img" style="--cc:${color}">${icon('dumbbell', 28)}</div><div class="row between"><span class="heading3">${name}</span>${inactive ? badge('neutral', n('Archived', 'Архивиран')) : ''}</div><span class="caption muted">${svc}</span><span class="caption secondary">${meta}</span></div>`;
const swatches = (on) => `<div class="row g2">${Object.values(C).slice(0, 6).map((c, i) => `<span class="sw-pick ${i === on ? 'on' : ''}" style="background:${c}"></span>`).join('')}</div>`;
const wClassTypes = (g) => web(g, 4, n('Catalog', 'Каталог'), `${catTabs(2)}
  <div class="row between"><span class="body secondary">${n('A class type uses the allowance of one Class service, so members know which offer covers it.', 'Секој вид час ја троши квотата на една услуга, па членовите знаат која понуда го покрива.')}</span>${btn('primary', `${icon('plus', 18)}${n('New class type', 'Нов вид час')}`, 'sm')}</div>
  <div class="ct-grid">
  ${ctCard(C.spin, 'Spin', n('Uses: Group classes', 'Користи: Групни часови'), n('45 min · 12 people · min 5', '45 мин. · 12 луѓе · мин. 5'))}
  ${ctCard(C.hiit, n('Morning HIIT', 'Утрински HIIT'), n('Uses: Group classes', 'Користи: Групни часови'), n('60 min · 16 people', '60 мин. · 16 луѓе'))}
  ${ctCard(C.pilates, 'Pilates', n('Uses: Reformer pilates', 'Користи: Реформер пилатес'), n('60 min · 12 people · min 4', '60 мин. · 12 луѓе · мин. 4'))}
  ${ctCard(C.yoga, n('Yoga', 'Јога'), n('Uses: Group classes', 'Користи: Групни часови'), n('60 min · 12 people', '60 мин. · 12 луѓе'))}
  ${ctCard(C.cross, 'CrossFit', n('Uses: Group classes', 'Користи: Групни часови'), n('60 min · 20 people', '60 мин. · 20 луѓе'))}
  ${ctCard(C.massage, n('Zumba', 'Зумба'), n('Uses: Group classes', 'Користи: Групни часови'), n('45 min · 25 people', '45 мин. · 25 луѓе'), true)}
  </div>`, { overlay: dialog(n('Edit class type', 'Уреди вид час'), `${field(n('Name', 'Име'), 'Spin')}
  ${select(n('Uses the allowance of', 'Ја троши квотата на'), n('Group classes (Class service)', 'Групни часови (услуга Час)'))}
  <div class="col g2"><span class="label">${n('Colour on the calendar', 'Боја во календарот')}</span>${swatches(3)}<span class="caption muted">${n('Only decoration: status is always shown with text.', 'Само украс: статусот секогаш е со текст.')}</span></div>
  <div class="three">${field(n('Duration', 'Траење'), n('45 min', '45 мин.'))}${field(n('Spots', 'Места'), '12')}${field(n('Minimum to run', 'Минимум'), '5')}</div>`,
  `${btn('ghost', n('Archive', 'Архивирај'))}${btn('secondary', n('Cancel', 'Откажи'))}${btn('primary', n('Save', 'Зачувај'))}`, 560) });

const wSpaces = (g) => settings(g, 2, `<div class="card g3"><div class="row between"><div class="row g3"><span class="heading2">${n('Center', 'Центар')}</span>${badge('success', n('Open', 'Отворено'))}</div>${select('', n('Center · Karposh 2', 'Центар · Карпош 2'))}</div>
  <div class="utabs">${[n('Details', 'Податоци'), n('Opening hours', 'Работно време'), n('Spaces', 'Простори')].map((t, i) => `<span class="${i === 2 ? 'ut-on' : ''}">${t}</span>`).join('')}</div>
  <div class="row between"><span class="body secondary">${n('Rooms and areas inside this location. Two classes can never use the same space at the same time.', 'Простории во оваа локација. Два часа никогаш не може да го користат истиот простор во исто време.')}</span>${btn('primary', `${icon('plus', 18)}${n('Add space', 'Додај простор')}`, 'sm')}</div>
  ${tbl([n('Space', 'Простор'), n('People', 'Луѓе'), n('Used for', 'Се користи за'), n('Booking', 'Резервации'), ''], [
    [`<span class="row g2">${icon('space', 18, 'muted')}<span class="body-strong">${n('Studio A', 'Студио А')}</span></span>`, '16', n('Classes', 'Часови'), '—', icon('more', 18, 'muted')],
    [`<span class="row g2">${icon('space', 18, 'muted')}<span class="body-strong">${n('Studio B', 'Студио Б')}</span></span>`, '12', n('Classes', 'Часови'), '—', icon('more', 18, 'muted')],
    [`<span class="row g2">${icon('space', 18, 'muted')}<span class="body-strong">${n('Main floor', 'Главна сала')}</span></span>`, '40', n('Classes, gym floor', 'Часови, теретана'), '—', icon('more', 18, 'muted')],
    [`<span class="row g2">${icon('flame', 18, 'muted')}<span class="body-strong">${n('Sauna', 'Сауна')}</span></span>`, '6', n('Facility: Sauna', 'Простор: Сауна'), n('45-min slots, 6 per slot', 'Термини од 45 мин., 6 по термин'), icon('more', 18, 'muted')],
    [`<span class="row g2">${icon('door', 18, 'muted')}<span class="body-strong">${n('Solarium', 'Солариум')}</span></span>`, '1', n('Facility: Solarium', 'Простор: Солариум'), n('Walk-in', 'Без термин'), icon('more', 18, 'muted')],
    [`<span class="row g2">${icon('space', 18, 'muted')}<span class="body-strong">${n('Room 2', 'Соба 2')}</span></span>`, '1', n('Appointments (massage)', 'Термини (масажа)'), '—', icon('more', 18, 'muted')]])}</div>`);

const staffTabs = (on) => `<div class="utabs">${[n('Profile', 'Профил'), n('Roles & locations', 'Улоги и локации'), n('Timesheet', 'Евиденција')].map((t, i) => `<span class="${i === on ? 'ut-on' : ''}">${t}</span>`).join('')}</div>`;
const wStaffDetail = (g) => web(g, 5, n('Staff', 'Персонал'), `${back(n('Staff', 'Персонал'))}
  <div class="row g4">${avatar('MI', 64)}<div class="col g1"><span class="h heading1">${MARKO()}</span><div class="row g2">${badge('neutral', n('Trainer', 'Тренер'))}<span class="caption muted">${n('Center, East · since March 2024', 'Центар, Исток · од март 2024')}</span></div></div></div>
  ${staffTabs(0)}
  <div class="three-col">
  <div class="card g3"><span class="heading2">${n('Public profile', 'Јавен профил')}</span>
   ${field(n('Bio', 'Биографија'), n('Strength coach for 8 years. Powerlifting, mobility, coming back after injuries.', 'Тренер по сила 8 години. Пауерлифтинг, мобилност, враќање по повреди.'), { cls: 'tall' })}
   <div class="col g2"><span class="label">${n('Specialties', 'Специјалности')}</span><div class="row g2 wrap">${chip(n('Strength', 'Сила'))}${chip(n('Mobility', 'Мобилност'))}${chip(n('Rehab', 'Рехабилитација'))}${chip('+', false)}</div></div>
   <div class="row between srow"><div><div class="body-strong">${n('Show on the gym page and in booking', 'Прикажи на страницата и при закажување')}</div><div class="caption muted">${n('Off = only staff see this profile', 'Исклучено = само персоналот го гледа')}</div></div>${tgl(true)}</div>
   <div class="row between srow"><div><div class="body-strong">${n('Semi-personal clients', 'Полуперсонални клиенти')}</div><div class="caption muted">${n('12 now', 'Сега 12')}</div></div><span class="field-sm w96">15</span></div></div>
  <div class="card g3"><span class="heading2">${n('Services', 'Услуги')}</span><span class="caption muted">${n('Appointment services Marko can be booked for', 'Услуги за кои Марко може да се закаже')}</span>
   ${[[n('Personal training', 'Персонален тренинг'), n('60 min · approval first', '60 мин. · со одобрување'), true], [n('Fitness assessment', 'Фитнес проценка'), n('30 min · instant', '30 мин. · веднаш'), true], [n('Massage', 'Масажа'), n('30/60 min · instant', '30/60 мин. · веднаш'), false], [n('Physiotherapy', 'Физиотерапија'), n('45 min · instant', '45 мин. · веднаш'), false]].map(([t, s, on]) => `<div class="row g3 srow">${chk(on)}<div class="grow"><div class="body-strong">${t}</div><div class="caption muted">${s}</div></div></div>`).join('')}</div>
  <div class="card g3"><div class="row between"><span class="heading2">${n('Availability', 'Работно време')}</span>${btn('secondary', n('Edit', 'Уреди'), 'sm')}</div>
   ${[[n('Mon', 'Пон'), `${chip('07:00–12:00')}${chip('16:00–20:00')}`], [n('Tue', 'Вто'), `${chip('07:00–12:00')}${chip('16:00–20:00')}`], [n('Wed', 'Сре'), `${chip('07:00–12:00')}${chip('16:00–20:00')}`], [n('Thu', 'Чет'), `${chip('07:00–12:00')}${chip('16:00–20:00')}`], [n('Fri', 'Пет'), `${chip('07:00–12:00')}`], [n('Sat', 'Саб'), `${chip(n('09:00–13:00 · East', '09:00–13:00 · Исток'))}`], [n('Sun', 'Нед'), `<span class="caption muted">${n('Not working', 'Не работи')}</span>`]].map(([d, c]) => `<div class="row g3 srow"><span class="label w48">${d}</span><div class="row g2 wrap">${c}</div></div>`).join('')}
   <span class="caption muted">${n('Center unless marked. Members see these hours as "when my trainer is in".', 'Центар ако не е означено. Членовите го гледаат ова како „кога е тренерот тука“.')}</span></div></div>`);

const hrs = (v, flag) => flag ? `<span class="badge b-danger">${v}</span>` : `<span class="body ${v === '—' ? 'muted' : ''}">${v}</span>`;
const wTimesheets = (g) => web(g, 5, n('Staff', 'Персонал'), `<div class="utabs">${[n('Staff', 'Персонал'), n('Invitations', 'Покани'), n('Timesheets', 'Евиденција')].map((t, i) => `<span class="${i === 2 ? 'ut-on' : ''}">${t}</span>`).join('')}</div>
  <div class="row between"><div class="row g3"><span class="iconbtn">${icon('chevL', 18)}</span><span class="heading3">${n('8–14 Dec', '8–14 дек.')}</span><span class="iconbtn">${icon('chevR', 18)}</span>${select('', n('All locations', 'Сите локации'))}</div>${btn('secondary', `${icon('download', 18)}${n('Export CSV', 'Извези CSV')}`, 'sm')}</div>
  <div class="banner b-warning">${icon('alert', 18)}<span class="body grow">${n('1 entry was still open at the end of the day. Fix it so the hours are right.', '1 евиденција остана отворена на крајот од денот. Поправете ја за часовите да бидат точни.')}</span></div>
  <div class="card">${tbl([n('Staff', 'Персонал'), ...days7(), n('Total', 'Вкупно'), n('Classes', 'Часови'), n('Appts', 'Термини')], [
    [person('MI', MARKO(), n('Trainer', 'Тренер')), hrs('8:30'), hrs(n('open', 'отворено'), true), hrs('4:31'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), '<span class="body-strong">13:01</span>', '6', '3'],
    [person('ES', ELENA(), n('Trainer', 'Тренер')), hrs('6:00'), hrs('5:45'), hrs('6:10'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), '<span class="body-strong">17:55</span>', '3', '4'],
    [person('IR', IVANA(), n('Trainer', 'Тренер')), hrs('—'), hrs('7:20'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), '<span class="body-strong">7:20</span>', '2', '0'],
    [person('JP', JOVAN(), n('Specialist', 'Специјалист')), hrs('6:00'), hrs('6:05'), hrs('2:15'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), '<span class="body-strong">14:20</span>', '0', '9'],
    [person('KD', n('Kristina Dimova', 'Кристина Димова'), n('Front desk', 'Рецепција')), hrs('8:00'), hrs('8:02'), hrs('6:40'), hrs('—'), hrs('—'), hrs('—'), hrs('—'), '<span class="body-strong">22:42</span>', '—', '—']])}</div>`,
  { overlay: dialog(n('Fix time entry', 'Поправи евиденција'), `<div class="row g3">${avatar('MI', 40)}<div><div class="body-strong">${MARKO()}</div><div class="caption muted">${n('Tue 9 Dec · Center', 'Вто 9 дек. · Центар')}</div></div></div>
  <div class="grid2">${field(n('Clock in', 'Почеток'), '07:50', { help: n('Scanned at the front desk', 'Скенирано на рецепција') })}${field(n('Clock out', 'Крај'), '16:30', { state: 'focus', help: n('Missing: never scanned', 'Недостасува: не е скенирано') })}</div>
  ${field(n('Reason (required)', 'Причина (задолжително)'), n('Forgot to clock out; left after the 16:00 class.', 'Заборави да се одјави; замина по часот во 16:00.'))}
  <span class="caption muted">${n('The original times stay on record with who changed them and why.', 'Оригиналните времиња остануваат запишани, со тоа кој ги сменил и зошто.')}</span>`,
  `${btn('secondary', n('Cancel', 'Откажи'))}${btn('primary', n('Save', 'Зачувај'))}`, 560) });

const bst = (k) => ({ ns: badge('danger', n('No-show', 'Не се појави')), at: badge('success', n('Attended', 'Присутен')), lc: badge('warning', n('Late cancel', 'Доцно откажано')), bk: badge('neutral', n('Booked', 'Резервирано')), cx: badge('neutral', n('Cancelled', 'Откажано')) }[k]);
const wMemberBookings = (g) => web(g, 2, n('Members', 'Членови'), `${back(n('Members', 'Членови'))}
  <div class="row g4">${avatar('GM', 64)}<div class="col g1"><span class="h heading1">${GORAN()}</span><span class="caption muted">${n('Member since May · Premium', 'Член од мај · Премиум')}</span></div></div>
  <div class="utabs">${[n('Overview', 'Преглед'), n('Plans & payments', 'Понуди и плаќања'), n('Bookings', 'Резервации'), n('Check-ins', 'Пријави'), n('Waiver', 'Изјава'), n('Notes', 'Белешки')].map((t, i) => `<span class="${i === 2 ? 'ut-on' : ''}">${t}</span>`).join('')}</div>
  <div class="banner b-danger">${icon('ban', 18)}<span class="body grow">${n("Can't book classes until Wed 17 Dec: 3 no-shows in 30 days.", 'Не може да резервира часови до сре 17 дек.: 3 непојавувања за 30 дена.')}</span>${btn('secondary', n('Lift block', 'Укини блокада'), 'sm')}</div>
  <div class="card">${tbl([n('When', 'Кога'), n('What', 'Што'), n('With', 'Со'), n('Status', 'Статус')], [
    [n('Fri 12 Dec 09:00', 'Пет 12 дек. 09:00'), n('PT · 60 min', 'ПТ · 60 мин.'), ELENA(), bst('bk')],
    [n('Mon 8 Dec 18:00', 'Пон 8 дек. 18:00'), 'Spin', MARKO(), bst('ns')],
    [n('Thu 4 Dec 19:00', 'Чет 4 дек. 19:00'), 'Pilates', IVANA(), bst('ns')],
    [n('Tue 2 Dec 07:00', 'Вто 2 дек. 07:00'), n('Morning HIIT', 'Утрински HIIT'), ELENA(), bst('lc')],
    [n('Fri 28 Nov 18:00', 'Пет 28 ноем. 18:00'), 'Spin', MARKO(), bst('ns')],
    [n('Wed 26 Nov 17:00', 'Сре 26 ноем. 17:00'), n('Sauna', 'Сауна'), '—', bst('at')]])}</div>`,
  { overlay: dialog(n('Lift booking block', 'Укини блокада'), `<span class="body secondary">${n('Goran can book classes again right away. The no-shows stay in his history.', 'Горан веднаш може пак да резервира. Непојавувањата остануваат во историјата.')}</span>
  ${field(n('Reason (required)', 'Причина (задолжително)'), n('Was ill on 8 Dec, brought a doctor\'s note.', 'Беше болен на 8 дек., донесе потврда.'), { state: 'focus' })}`,
  `${btn('secondary', n('Cancel', 'Откажи'))}${btn('primary', n('Lift block', 'Укини блокада'))}`, 520) });

// ======================================================================
// Kiosks: facility door + time clock
// ======================================================================
const kFacIdle = (g) => `<div class="screen kiosk"><div class="k-top row between"><div class="row g3"><span class="logo lg">${g.ini}</span><div><div class="h heading1">${n('Sauna', 'Сауна')}</div><div class="body secondary">${g.name} · ${CENTER()}</div></div></div><span class="heading2 secondary">15:57</span></div>
  <div class="k-mid col center g6"><span class="k-scan">${icon('flame', 140)}</span><div class="h display xl center-t">${n('Scan to enter the sauna', 'Скенирајте за влез во сауната')}</div><div class="body-l secondary center-t">${n('Booked for 16:00? You can scan from 15:55.', 'Имате термин во 16:00? Може да скенирате од 15:55.')}</div></div>
  <div class="k-foot row center g2"><span class="live-dot"></span><span class="body-l secondary">${n('Next slot 16:00–16:45 · 6 of 6 booked', 'Следен термин 16:00–16:45 · 6 од 6')}</span></div></div>`;
const kRes = (tone, ic, head, name, line, sub, foot) => `<div class="screen kiosk res-${tone}"><div class="k-mid col center g6">
  <span class="res-icon big">${icon(ic, 96)}</span><div class="display xl res-text center-t">${head}</div>
  <span class="photo">${avatar(name[0], 168)}</span><div class="heading1">${name[1]}</div><div class="heading2 res-text">${line}</div><div class="body-l secondary center-t">${sub}</div>
  </div><div class="k-foot center-t caption muted">${foot}</div></div>`;
const kFacOk = () => kRes('success', 'check', n('Enjoy the sauna!', 'Уживајте во сауната!'), ['AP', ANA()], n('Sauna · 16:00–16:45', 'Сауна · 16:00–16:45'), n('Visit 2 of 4 this month', '2. посета од 4 овој месец'), n('Back to the scanner in 3 s', 'Враќање на скенерот за 3 сек.'));
const kFacNo = () => kRes('danger', 'x', n('Not allowed', 'Не е дозволено'), ['BT', BOJAN()], n('Your plan has no sauna', 'Вашата понуда нема сауна'), n('Ask at the front desk about offers with the sauna.', 'Прашајте на рецепција за понуди со сауна.'), n('Back to the scanner in 3 s', 'Враќање на скенерот за 3 сек.'));
const kClock = () => kRes('info', 'clock', n('Clocked in', 'Пријавена смена'), ['MI', MARKO()], n('07:52 · Center', '07:52 · Центар'), n('Have a good shift. Scan again when you leave to clock out.', 'Добра смена. Скенирајте пак кога заминувате.'), n('Back to the scanner in 3 s', 'Враќање на скенерот за 3 сек.'));

// ---------- boards ----------
const member = [mClasses, mClassFull, mClassBooked, mAppointments, mProviders, mSlots, mRequested, mFacilities, mMyBookings, mBlocked];
const staff = [tToday, tRoster, tAppt, tMembers, tMember, tRequests, tProfile, tAvailability, tClock, sToday];
const webAll = [wCalendar, wSchedules, wSession, wAppointments, wFacilities, wClassTypes, wSpaces, wStaffDetail, wTimesheets, wMemberBookings];
const kiosk = [kFacIdle, kFacOk, kFacNo, kClock];

export const specs = [
  ['P2 · Mobile · Member scheduling · Iron Peak · Light · English', 'Classes · Class detail (full → waitlist) · Class detail (booked, needs N more to run) · Appointments · Choose a trainer · Free times · Request sent · Facilities (sauna slots, walk-in) · My bookings (claim a spot) · Booking blocked (no-shows)', GYMS.iron, 'light', 'en', member],
  ['P2 · Mobile · Member scheduling · Zen Flow · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.zen, 'dark', 'mk', member],
  ['P2 · Mobile · Trainer & specialist · Zen Flow · Light · English', 'Today (clock, classes, run anyway) · Class roster (attendance) · Appointment detail · My members (in the gym now first) · Member profile · Requests (approve / decline) · Profile (Staff / Member switch, services, availability) · Edit availability · Clock in / out QR · Specialist Today (no "My members" tab)', GYMS.zen, 'light', 'en', staff],
  ['P2 · Mobile · Trainer & specialist · Iron Peak · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', staff],
  ['P2 · Web · Scheduling & staff · Iron Peak · Light · English', 'Week calendar per space · Class schedules + new recurring class (space conflict) · Session detail + roster + waitlist · Appointments per provider · Facility bookings · Class types · Spaces · Staff detail (profile, services, availability) · Timesheets (fix an open entry) · Member bookings (lift a no-show block)', GYMS.iron, 'light', 'en', webAll],
  ['P2 · Web · Scheduling & staff · Zen Flow · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.zen, 'dark', 'mk', webAll],
  ['P2 · Kiosk · Facility door & time clock · Zen Flow · Light · English', 'Sauna door idle · Allowed · Denied (no sauna in the plan) · Staff clocked in', GYMS.zen, 'light', 'en', kiosk],
  ['P2 · Kiosk · Facility door & time clock · Iron Peak · Dark · Македонски', 'Same screens in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', kiosk],
];

export const p2Css = `
.wrap{flex-wrap:wrap}.full-w{width:100%}.mt4{margin-top:4px}.self-c{align-self:center}.tight{padding:12px 14px}
.btn-danger{background:var(--surface);color:var(--d-txt);border:1px solid var(--d-txt)}.grow-btn{flex:1}
.cls-hero{border-left:6px solid var(--cc);padding:4px 0 4px 14px;display:flex;flex-direction:column;gap:2px}.cls-hero .overline{color:var(--t3)}
.min-bar{position:relative;overflow:visible}.min-bar i{position:absolute;top:-4px;bottom:-4px;width:2px;background:var(--t1)}
.slots{display:grid;grid-template-columns:repeat(4,1fr);gap:8px}
.slot{padding:12px 0;text-align:center;border:1px solid var(--bd2);border-radius:10px;font-size:15px;font-weight:600;background:var(--surface)}
.slot.on{background:var(--bp);color:var(--bonp);border-color:var(--bp)}.slot.off{color:var(--t4);background:var(--muted-bg);border-color:transparent;text-decoration:line-through;font-weight:500}
.fac{flex:1;display:flex;flex-direction:column;gap:4px;padding:12px;border:1px solid var(--bd);border-radius:14px;background:var(--surface);color:var(--t2)}
.fac-on{border:2px solid var(--bp);color:var(--t1)}.fac-on .ic{color:var(--bp)}
.claim{border:2px solid var(--focus)}
.clock{gap:10px}
.tl{display:flex;gap:12px;align-items:flex-start}.tl-t{width:44px;padding-top:14px;color:var(--t2)}.tl-b{flex:1;min-width:0}.tl.done{opacity:.6}
.col-cell{flex-direction:column;align-items:flex-start;gap:8px}
.free{border:1.5px dashed var(--bd2);border-radius:14px;padding:12px 16px;color:var(--t3);font-size:13px}
.att{display:inline-flex;align-items:center;gap:4px;padding:6px 10px;border-radius:999px;border:1px solid var(--bd2);font-size:13px;font-weight:600;color:var(--t2);white-space:nowrap}
.att.on{background:var(--s-sub);color:var(--s-txt);border-color:transparent}
.stats3{display:grid;grid-template-columns:repeat(3,1fr);gap:8px}.stats3>div{display:flex;flex-direction:column;align-items:center;padding:10px;background:var(--surface);border:1px solid var(--bd);border-radius:14px}
.chip-x{display:inline-flex;align-items:center;gap:6px}.w48{width:48px}.w64{width:64px;flex:none}
.week{display:flex;justify-content:space-between;align-items:flex-end;height:96px;padding-top:8px}.wk{display:flex;flex-direction:column;align-items:center;gap:6px}
.wk-bar{width:28px;height:64px;border-radius:8px;background:var(--muted-bg);display:flex;align-items:flex-end;overflow:hidden}.wk-bar i{display:block;width:100%;background:var(--bp)}
.tight-body{gap:14px;padding-top:16px}
.cal{background:var(--surface);border:1px solid var(--bd);border-radius:14px;overflow:hidden;flex:1}
.cal-head{display:grid;grid-template-columns:56px repeat(var(--cols),1fr);border-bottom:1px solid var(--bd)}
.cal-head span{padding:10px 12px;font-size:13px;font-weight:600;color:var(--t2);border-left:1px solid var(--bd)}.cal-head span:first-child{border-left:none}
.cal-head span.today{color:var(--bp)}.cal-head em{display:block;font-style:normal;font-weight:400;color:var(--t3)}
.cal-body{position:relative}.hr{position:absolute;left:8px;transform:translateY(2px)}.hl{position:absolute;left:56px;right:0;height:1px;background:var(--bd)}
.col-bg{position:absolute;top:0;bottom:0;border-left:1px solid var(--bd)}.col-bg.today{background:color-mix(in srgb,var(--bp) 5%,transparent)}
.cal-off{position:absolute;background:repeating-linear-gradient(135deg,var(--muted-bg) 0 6px,transparent 6px 12px)}
.blk-layer{position:absolute;inset:0;display:grid}
.blk{position:relative;grid-row:1;align-self:start;margin:0 4px;border-radius:8px;padding:4px 8px;background:color-mix(in srgb,var(--cc) 16%,var(--surface));border-left:4px solid var(--cc);overflow:hidden;color:var(--t1)}
.blk .caption{color:var(--t2);font-size:12px;line-height:16px}.blk .label{font-size:13px;line-height:18px;font-weight:600}
.blk.cancel{opacity:.55}.blk.warn{outline:2px dashed var(--w-txt);outline-offset:-2px}
.blk.req{background:var(--surface);border:1.5px dashed var(--cc);border-left:4px solid var(--cc)}
.blk.cls{background:var(--muted-bg);border-left-color:var(--t4)}.blk.noshow{opacity:.6}.blk.noshow .caption{color:var(--d-txt)}
.blk.short{padding:2px 8px;display:flex;align-items:center}.blk.short .label{white-space:nowrap;overflow:hidden;text-overflow:ellipsis;font-size:12px;line-height:16px}.blk.short .caption{font-weight:400}.blk.short .blk-tag{position:static;margin-left:auto;padding-left:6px;white-space:nowrap}
.daychips .chip{padding:6px 8px;font-size:12px}
.blk-tag{position:absolute;right:6px;top:5px;display:inline-flex;align-items:center;gap:3px;font-size:11px;font-weight:600;color:var(--w-txt)}
.now{position:absolute;height:2px;background:var(--d-txt)}
.ap-wrap{display:grid;grid-template-columns:1fr 340px;gap:16px;align-items:start}
.sw{width:12px;height:12px;border-radius:4px;display:inline-block;flex:none}.sw.lg{width:18px;height:18px;border-radius:6px}
.avs{display:flex}.avs .avatar{border:2px solid var(--surface);margin-left:-4px;font-size:10px!important}.avs .avatar:first-child{margin-left:0}
.ct-grid{display:grid;grid-template-columns:repeat(3,1fr);gap:16px}
.ct-img{height:72px;border-radius:10px;background:color-mix(in srgb,var(--cc) 22%,var(--surface));color:var(--cc);display:flex;align-items:center;justify-content:center}
.sw-pick{width:32px;height:32px;border-radius:10px;display:inline-block}.sw-pick.on{outline:2px solid var(--focus);outline-offset:2px}
.three-col{display:grid;grid-template-columns:1.1fr 1fr 1fr;gap:16px;align-items:start}
.tall .input{align-items:flex-start;min-height:88px}
.res-info{background:var(--i-sub)}.res-info .res-text{color:var(--i-txt)}.res-info .res-icon{background:#1D4ED8}
`;

if (process.argv[1] && /p2\.mjs$/.test(process.argv[1])) {
  const boards = specs.map((s) => board(...s));
  writeFileSync(process.argv[2], page('LiftArena Phase 2 mockups', boards, extraCss + p2Css));
  console.log('screens', specs.reduce((a, s) => a + s[5].length, 0), 'on', boards.length, 'boards');
}
