// Phase 1 screen mockups. Usage (from the repo root): node design/mockups/p1.mjs design/mockups/mockups-p1.html
// Builds on the helpers and tokens in gen.mjs; its own helpers are exported for p2.mjs.
import { writeFileSync } from 'node:fs';
import { L, money, P, icon, qr, badge, btn, avatar, status, tabbar, sidebar, topbar, GYMS, board, page } from './gen.mjs';

Object.assign(P, {
  mail: '<rect width="20" height="16" x="2" y="4" rx="2"/><path d="m22 7-8.97 5.7a1.94 1.94 0 0 1-2.06 0L2 7"/>',
  lock: '<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>',
  eye: '<path d="M2 12s3-7 10-7 10 7 10 7-3 7-10 7-10-7-10-7Z"/><circle cx="12" cy="12" r="3"/>',
  snow: '<line x1="2" x2="22" y1="12" y2="12"/><line x1="12" x2="12" y1="2" y2="22"/><path d="m20 16-4-4 4-4"/><path d="m4 8 4 4-4 4"/><path d="m16 4-4 4-4-4"/><path d="m8 20 4-4 4 4"/>',
  receipt: '<path d="M4 2v20l2-1 2 1 2-1 2 1 2-1 2 1 2-1 2 1V2l-2 1-2-1-2 1-2-1-2 1-2-1-2 1Z"/><path d="M16 8h-6a2 2 0 1 0 0 4h4a2 2 0 1 1 0 4H8"/><path d="M12 17.5v-11"/>',
  logout: '<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" x2="9" y1="12" y2="12"/>',
  refresh: '<path d="M3 12a9 9 0 0 1 9-9 9.75 9.75 0 0 1 6.74 2.74L21 8"/><path d="M21 3v5h-5"/><path d="M21 12a9 9 0 0 1-9 9 9.75 9.75 0 0 1-6.74-2.74L3 16"/><path d="M8 16H3v5"/>',
  filter: '<polygon points="22 3 2 3 10 12.46 10 19 14 21 14 12.46 22 3"/>',
  more: '<circle cx="12" cy="12" r="1"/><circle cx="19" cy="12" r="1"/><circle cx="5" cy="12" r="1"/>',
  tablet: '<rect width="16" height="20" x="4" y="2" rx="2" ry="2"/><line x1="12" x2="12.01" y1="18" y2="18"/>',
  building: '<rect width="16" height="20" x="4" y="2" rx="2"/><path d="M9 22v-4h6v4"/><path d="M8 6h.01M16 6h.01M12 6h.01M12 10h.01M12 14h.01M16 10h.01M16 14h.01M8 10h.01M8 14h.01"/>',
  shield: '<path d="M20 13c0 5-3.5 7.5-7.66 8.95a1 1 0 0 1-.67-.01C7.5 20.5 4 18 4 13V6a1 1 0 0 1 1-1c2 0 4.5-1.2 6.24-2.72a1.17 1.17 0 0 1 1.52 0C14.51 3.81 17 5 19 5a1 1 0 0 1 1 1z"/>',
  cash: '<rect width="20" height="12" x="2" y="6" rx="2"/><circle cx="12" cy="12" r="2"/><path d="M6 12h.01M18 12h.01"/>',
  trash: '<path d="M3 6h18"/><path d="M19 6v14c0 1-1 2-2 2H7c-1 0-2-1-2-2V6"/><path d="M8 6V4c0-1 1-2 2-2h4c1 0 2 1 2 2v2"/>',
  info: '<circle cx="12" cy="12" r="10"/><path d="M12 16v-4"/><path d="M12 8h.01"/>',
  phone: '<rect width="14" height="20" x="5" y="2" rx="2" ry="2"/><path d="M12 18h.01"/>',
  download: '<path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" x2="12" y1="15" y2="3"/>',
  globe: '<circle cx="12" cy="12" r="10"/><path d="M12 2a14.5 14.5 0 0 0 0 20 14.5 14.5 0 0 0 0-20"/><path d="M2 12h20"/>',
  bold: '<path d="M6 12h9a4 4 0 0 1 0 8H7a1 1 0 0 1-1-1V5a1 1 0 0 1 1-1h7a4 4 0 0 1 0 8"/>',
  list: '<path d="M3 12h.01"/><path d="M3 18h.01"/><path d="M3 6h.01"/><path d="M8 12h13"/><path d="M8 18h13"/><path d="M8 6h13"/>',
});

GYMS.lift = { key: 'lift', name: 'LiftArena', ini: 'LA', primary: '#4F46E5', secondary: '#312E81', accent: '#F59E0B', font: 'Inter' };

// ---------- helpers ----------
const field = (label, value, o = {}) => `<div class="col g2 ${o.cls || ''}">${label ? `<span class="label">${label}</span>` : ''}<div class="input ${o.state || ''}">${o.icon ? icon(o.icon, 18, 'muted') : ''}<span class="body grow ${o.ph ? 'muted' : ''}">${value}</span>${o.right || ''}</div>${o.help ? `<span class="caption ${o.state === 'error' ? 'st-danger' : 'muted'}">${o.help}</span>` : ''}</div>`;
const select = (label, value, o = {}) => field(label, value, { ...o, right: icon('chevD', 18, 'muted') });
const tgl = (on) => `<span class="tgl ${on ? 'on' : ''}"><span></span></span>`;
const seg = (items, on) => `<div class="seg">${items.map((t, i) => `<span class="${i === on ? 'seg-on' : ''}">${t}</span>`).join('')}</div>`;
const back = (t) => `<div class="row g2 secondary">${icon('chevL', 22)}<span class="label">${t}</span></div>`;
const chk = (on = true) => `<span class="chk ${on ? '' : 'off'}">${icon('check', 14)}</span>`;
const settingRow = (ic, t, sub, right, cls = '') => `<div class="lrow ${cls}">${ic ? `<span class="row-ic">${icon(ic, 20)}</span>` : ''}<div class="grow"><div class="body-strong">${t}</div>${sub ? `<div class="caption muted">${sub}</div>` : ''}</div>${right ?? icon('chevR', 20, 'muted')}</div>`;
const gymLogo = (ini, color, s = 40) => `<span class="logo" style="background:${color};color:#fff;width:${s}px;height:${s}px">${ini}</span>`;

function ms(content, o = {}) {
  return `<div class="screen mobile ${o.cls || ''}">${status()}<div class="m-content ${o.cta ? 'pb-cta' : ''} ${o.ccls || ''}">${content}</div>${o.overlay || ''}${o.tab !== undefined ? tabbar(o.tabKind || 'member', o.tab) : ''}${o.cta ? `<div class="cta">${o.cta}</div>` : ''}</div>`;
}
const homeHead = (g) => `<header class="row between"><div class="row g3"><span class="logo">${g.ini}</span><div><div class="h heading3">${g.name}</div><div class="caption muted">${L('Center · Skopje', 'Центар · Скопје')}</div></div></div><div class="row g2"><span class="iconbtn">${icon('msg', 22)}</span><span class="iconbtn">${icon('bell', 22)}</span></div></header>`;
const occ = (dim) => `<div class="card ${dim ? 'dim' : ''}"><div class="overline muted">${L('Live now', 'Сега во салата')}</div><div class="row g2 base"><span class="display">${dim ? '—' : '~42'}</span><span class="body muted">${L('people in the gym', 'луѓе во салата')}</span></div><div class="bar"><span style="width:${dim ? 0 : 35}%"></span></div>${dim ? `<div class="caption muted">${L('Updated 18:02', 'Ажурирано 18:02')}</div>` : ''}</div>`;

// ---------- mobile: sign up & join ----------
const aWelcome = () => ms(`<div class="col center g6 welcome">
  <span class="logo xl">LA</span>
  <div class="col center g2"><div class="display center-t">LiftArena</div><div class="body-l secondary center-t">${L('Your gym in your pocket: book classes, check in, track workouts.', 'Вашата теретана во џеб: резервирајте часови, пријавете се, следете ги тренинзите.')}</div></div>
  </div>
  <div class="col g3 bottom-stack">
  <span class="overline muted center-t">${L('Language', 'Јазик')}</span>${seg(['Македонски', 'English'], L(1, 0))}
  ${btn('primary', L('Create account', 'Креирај профил'), 'full')}${btn('secondary', L('Log in', 'Најава'), 'full')}
  <span class="caption muted center-t">${L('Gym owner? Set up your gym on the web.', 'Сопственик на теретана? Поставете ја на веб.')}</span></div>`);

const aLogin = () => ms(`${back(L('Back', 'Назад'))}
  <div><div class="h heading1">${L('Welcome back', 'Добредојдовте назад')}</div><div class="body secondary">${L('Log in to see your gyms.', 'Најавете се за да ги видите вашите теретани.')}</div></div>
  ${field(L('Email', 'Е-пошта'), 'ana@example.com', { icon: 'mail' })}
  ${field(L('Password', 'Лозинка'), '••••••••••', { icon: 'lock', state: 'focus', right: icon('eye', 18, 'muted') })}
  <span class="label link">${L('Forgot password?', 'Ја заборавивте лозинката?')}</span>
  ${btn('primary', L('Log in', 'Најава'), 'full')}
  <div class="divider"><span class="caption muted">${L('or', 'или')}</span></div>
  ${btn('secondary', `${icon('globe', 18)}${L('Continue with Google', 'Продолжи со Google')}`, 'full')}
  <span class="body secondary center-t">${L('No account yet?', 'Немате профил?')} <span class="link body-strong">${L('Create one', 'Креирајте')}</span></span>`);

const aRegister = () => ms(`${back(L('Back', 'Назад'))}
  <div class="col g2"><div class="row g2"><span class="pstep on"></span><span class="pstep on"></span><span class="pstep"></span></div><span class="caption muted">${L('Step 2 of 3 · Personal details', 'Чекор 2 од 3 · Лични податоци')}</span></div>
  <div class="h heading1">${L('About you', 'За вас')}</div>
  <div class="grid2">${field(L('First name', 'Име'), 'Ana')}${field(L('Last name', 'Презиме'), 'Petrovska')}</div>
  ${field(L('Phone', 'Телефон'), '+389 70 123 456', { help: L('For urgent messages like a cancelled class', 'За итни пораки, на пр. откажан час') })}
  ${field(L('Date of birth', 'Датум на раѓање'), '14.03.1998', { icon: 'calendar' })}
  <div class="col g2"><span class="label">${L('Gender', 'Пол')}</span>${seg([L('Female', 'Женски'), L('Male', 'Машки'), L('Other', 'Друго'), L('Skip', 'Не кажувам')], 0)}</div>
  ${select(L('App language', 'Јазик на апликацијата'), L('English', 'Македонски'))}`, { cta: btn('primary', L('Continue', 'Продолжи'), 'full') });

const aConfirm = () => ms(`<div class="col center g5 welcome">
  <span class="big-ic">${icon('mail', 44)}</span>
  <div class="h heading1 center-t">${L('Check your inbox', 'Проверете ја е-поштата')}</div>
  <div class="body secondary center-t">${L('We sent a confirmation link to', 'Испративме линк за потврда на')}<br><span class="body-strong" style="color:var(--t1)">ana@example.com</span></div>
  </div><div class="col g3 bottom-stack">${btn('primary', L('Open email app', 'Отвори е-пошта'), 'full')}${btn('ghost', L('Resend email (45 s)', 'Испрати повторно (45 сек.)'), 'full')}<span class="caption muted center-t">${L('Wrong address?', 'Погрешна адреса?')} <span class="link">${L('Change it', 'Сменете ја')}</span></span></div>`);

const aNewPassword = () => ms(`${back(L('Log in', 'Најава'))}
  <div><div class="h heading1">${L('Set a new password', 'Нова лозинка')}</div><div class="body secondary">${L('For ana@example.com', 'За ana@example.com')}</div></div>
  ${field(L('New password', 'Нова лозинка'), '••••••••', { icon: 'lock', state: 'focus', right: icon('eye', 18, 'muted') })}
  <div class="col g2">
   <div class="row g2">${chk()}<span class="caption secondary">${L('At least 8 characters', 'Најмалку 8 знаци')}</span></div>
   <div class="row g2">${chk()}<span class="caption secondary">${L('A number', 'Број')}</span></div>
   <div class="row g2">${chk(false)}<span class="caption muted">${L('An upper-case letter', 'Голема буква')}</span></div></div>
  ${field(L('Repeat password', 'Повторете ја лозинката'), '', { icon: 'lock' })}
  <div class="banner b-info">${icon('info', 18)}<span class="caption">${L('You will be logged out on your other devices.', 'Ќе бидете одјавени од другите уреди.')}</span></div>`, { cta: btn('primary', L('Save password', 'Зачувај лозинка'), 'full') });

const aFind = () => ms(`<div class="h heading1">${L('Find your gym', 'Најдете ја вашата теретана')}</div>
  <div class="scan-cta">${icon('scan', 32)}<div class="grow"><div class="body-strong">${L('Scan the QR poster', 'Скенирајте го QR-постерот')}</div><div class="caption">${L('Every LiftArena gym has one at the reception', 'Секоја теретана има еден на рецепција')}</div></div>${icon('chevR', 20)}</div>
  <div class="divider"><span class="caption muted">${L('or search', 'или пребарајте')}</span></div>
  ${field('', L('Skopje', 'Скопје'), { icon: 'search', state: 'focus' })}
  <div class="list">
  <div class="lrow">${gymLogo('IP', '#B91C1C')}<div class="grow"><div class="body-strong">Iron Peak</div><div class="caption muted">${L('Center, Skopje · 2 locations', 'Центар, Скопје · 2 локации')}</div></div>${icon('chevR', 20, 'muted')}</div>
  <div class="lrow">${gymLogo('ZF', '#0F766E')}<div class="grow"><div class="body-strong">Zen Flow</div><div class="caption muted">${L('Karposh, Skopje', 'Карпош, Скопје')}</div></div>${icon('chevR', 20, 'muted')}</div>
  <div class="lrow">${gymLogo('PF', '#7C3AED')}<div class="grow"><div class="body-strong">Pulse Fitness</div><div class="caption muted">${L('Aerodrom, Skopje', 'Аеродром, Скопје')}</div></div>${icon('chevR', 20, 'muted')}</div>
  </div>`);

const aPreview = () => `<div class="screen mobile brand-zen">${status()}<div class="hero-g"><div class="row between">${icon('chevL', 22)}<span></span></div><span class="logo lg inv">ZF</span><div class="h heading1">Zen Flow</div><div class="body">${L('Yoga, pilates and strength in Karposh', 'Јога, пилатес и сила во Карпош')}</div></div>
  <div class="m-content pb-cta">
  <div class="card g2"><div class="row g2">${icon('pin', 18, 'muted')}<span class="body">${L('Partizanska 12, Skopje', 'Партизанска 12, Скопје')}</span></div><div class="row g2">${icon('clock', 18, 'muted')}<span class="body">${L('Open today 07:00–22:00', 'Денес отворено 07:00–22:00')}</span>${badge('success', L('Open now', 'Отворено'))}</div></div>
  <div class="heading2">${L('Offers', 'Понуди')}</div>
  <div class="list">${settingRow('', L('Monthly', 'Месечна'), L('Gym access · unlimited', 'Пристап · неограничено'), `<span class="body-strong">${money(1800)}</span>`)}${settingRow('', L('Yoga 8 classes', 'Јога 8 часа'), L('Group classes · 8 per month', 'Групни часови · 8 месечно'), `<span class="body-strong">${money(2200)}</span>`)}</div>
  <div class="heading2">${L('Trainers', 'Тренери')}</div>
  <div class="row g4">${['IR', 'ES', 'MK'].map((i, k) => `<div class="col center g1">${avatar(i, 56)}<span class="caption">${[L('Ivana', 'Ивана'), L('Elena', 'Елена'), L('Mila', 'Мила')][k]}</span></div>`).join('')}</div>
  </div><div class="cta">${btn('primary', L('Join Zen Flow', 'Зачлени се во Zen Flow'), 'full')}<span class="caption muted center-t">${L('Free to join. Buy an offer now or at the front desk.', 'Зачленувањето е бесплатно. Купете понуда сега или на рецепција.')}</span></div></div>`;

const sigPath = '<svg width="240" height="70" viewBox="0 0 240 70" fill="none" stroke="var(--t1)" stroke-width="2.5" stroke-linecap="round"><path d="M10 50 C 25 10, 35 10, 40 45 S 55 60, 62 30 S 80 15, 85 40 S 100 55, 110 35 C 118 22, 125 25, 128 38 S 140 50, 150 30 C 160 12, 170 20, 168 40 S 185 55, 200 35 S 220 25, 232 30"/></svg>';
const aWaiver = () => ms(`${back(L('Zen Flow', 'Zen Flow'))}
  <div><div class="h heading1">${L('Sign the waiver', 'Потпишете ја изјавата')}</div><div class="caption muted">${L('Required before your first visit · version 2', 'Задолжително пред првата посета · верзија 2')}</div></div>
  <div class="waiver body secondary"><p class="body-strong" style="color:var(--t1)">${L('Liability waiver', 'Изјава за одговорност')}</p><p>${L('I confirm that I am in good health and able to exercise. I will follow the instructions of the staff and use the equipment as intended.', 'Потврдувам дека сум со добро здравје и можам да вежбам. Ќе ги следам упатствата на персоналот и ќе ја користам опремата наменски.')}</p><p>${L('I understand that training carries a risk of injury and that I train at my own risk, except where the gym is at fault…', 'Разбирам дека тренирањето носи ризик од повреда и дека тренирам на сопствен ризик, освен кога вината е на теретаната…')}</p></div>
  <div class="row g2">${chk()}<span class="body">${L('I have read and agree to the waiver', 'Ја прочитав и се согласувам со изјавата')}</span></div>
  <div class="col g2"><div class="row between"><span class="label">${L('Your signature', 'Вашиот потпис')}</span><span class="label link">${L('Clear', 'Избриши')}</span></div><div class="sig">${sigPath}<span class="sig-line"></span><span class="caption muted">Ana Petrovska</span></div></div>
  <div class="banner b-info">${icon('info', 18)}<span class="caption">${L('Under 18? A parent or guardian signs here too.', 'Под 18 години? Потпишува и родител или старател.')}</span></div>`, { cls: 'brand-zen', cta: btn('primary', L('Sign and continue', 'Потпиши и продолжи'), 'full') });

// ---------- mobile: membership & profile ----------
const bGyms = () => ms(`<div class="h heading1">${L('My gyms', 'Мои теретани')}</div>
  <div class="list">
  <div class="lrow sel">${gymLogo('IP', 'var(--bp)')}<div class="grow"><div class="body-strong">Iron Peak</div><div class="row g2">${badge('neutral', L('Member', 'Член'))}<span class="caption muted">${L('Center', 'Центар')}</span></div></div>${chk()}</div>
  <div class="lrow">${gymLogo('ZF', '#0F766E')}<div class="grow"><div class="body-strong">Zen Flow</div><div class="row g2">${badge('info', L('Trainer', 'Тренер'))}${badge('neutral', L('Member', 'Член'))}</div></div>${icon('chevR', 20, 'muted')}</div>
  </div>
  <div class="caption muted">${L('The app switches colors and logo to the gym you choose.', 'Апликацијата ги менува боите и логото според избраната теретана.')}</div>
  ${btn('secondary', `${icon('plus', 18)}${L('Join another gym', 'Зачлени се во друга теретана')}`, 'full')}`, { tab: 4 });

const bMembership = () => ms(`${back(L('Profile', 'Профил'))}<div class="h heading1">${L('My membership', 'Моја членарина')}</div>
  <div class="card g2"><div class="row between"><span class="heading3">${L('Monthly with trainer', 'Месечна со тренер')}</span>${badge('success', L('Active', 'Активна'))}</div>
   <div class="body secondary">${money(2400)} / ${L('month', 'месец')} · ${L('next payment 1 Jan', 'следно плаќање 1 јан.')}</div>
   <div class="row g2 caption muted">${icon('card', 16)}Visa •••• 4242</div>
   <div class="usage"><div class="row between"><span class="label">${L('Sauna', 'Сауна')}</span><span class="caption muted">${L('3 of 4 left', 'уште 3 од 4')}</span></div><div class="bar thin"><span style="width:75%"></span></div></div>
   <div class="row g3 trainer-row">${avatar('MI', 32)}<div class="grow"><div class="label">${L('Trainer: Marko Ilievski', 'Тренер: Марко Илиевски')}</div><div class="caption muted">${L('Can be changed at renewal (1 Jan)', 'Може да се смени при обновување (1 јан.)')}</div></div></div></div>
  <div class="list">
  ${settingRow('snow', L('Freeze membership', 'Замрзни членарина'), L('Up to 30 days a year · 30 left', 'До 30 дена годишно · уште 30'))}
  ${settingRow('users', L('Change trainer from 1 Jan', 'Смени тренер од 1 јан.'), L('Marko has 3 free spots', 'Марко има 3 слободни места'))}
  ${settingRow('card', L('Payment method', 'Начин на плаќање'), 'Visa •••• 4242')}
  ${settingRow('x', `<span class="st-danger">${L('Cancel membership', 'Откажи членарина')}</span>`, L('Minimum commitment until 31 Mar', 'Минимална обврска до 31 мар.'))}
  </div>`, { tab: 4 });

const offerCard = (name, price, per, items, b) => `<div class="card g2 ${b ? 'pick-on' : ''}"><div class="row between"><span class="heading3">${name}</span>${b || ''}</div><div class="row g2 base"><span class="heading2">${price}</span><span class="caption muted">${per}</span></div><div class="caption secondary">${items}</div></div>`;
const bOffers = () => ms(`${back(L('Profile', 'Профил'))}<div class="h heading1">${L('Offers', 'Понуди')}</div>
  ${offerCard(L('Monthly', 'Месечна'), money(1800), L('/ month', '/ месец'), L('Gym access · unlimited', 'Пристап · неограничено'))}
  ${offerCard(L('Monthly with trainer', 'Месечна со тренер'), money(2400), L('/ month', '/ месец'), L('Gym access · semi-personal training · sauna 4×', 'Пристап · полуперсонален тренинг · сауна 4×'), badge('brand', L('Most popular', 'Најпопуларна')))}
  ${offerCard('Premium', money(3500), L('/ month', '/ месец'), L('Gym · 8 group classes · sauna 4× · massage 1×', 'Теретана · 8 групни часа · сауна 4× · масажа 1×'))}
  ${offerCard(L('PT 12 sessions', 'ПТ 12 термини'), money(6000), L('one-time · 30 days', 'еднократно · 30 дена'), L('Personal training · 12 sessions', 'Персонален тренинг · 12 термини'))}
  ${offerCard(L('Day pass', 'Дневна карта'), money(300), L('one-time', 'еднократно'), L('Gym access for one day', 'Пристап за еден ден'))}`, { tab: 4 });

const bPay = () => ms(`${back(L('Offers', 'Понуди'))}<div class="h heading1">${L('Monthly with trainer', 'Месечна со тренер')}</div><div class="display">${money(2400)}</div>`, {
  overlay: `<div class="scrim"></div><div class="sheet"><span class="handle"></span>
  <div class="row between"><span class="heading2">${L('Pay', 'Плати')} ${money(2400)}</span>${icon('x', 22, 'muted')}</div>
  <div class="caption muted">${L('Monthly with trainer · renews monthly · trainer Marko', 'Месечна со тренер · се обновува месечно · тренер Марко')}</div>
  ${field(L('Card number', 'Број на картичка'), '4242 4242 4242 4242', { icon: 'card', state: 'focus' })}
  <div class="grid2">${field(L('Expiry', 'Важи до'), '12 / 28')}${field('CVC', '•••')}</div>
  <div class="row between"><span class="body">${L('Save card for renewals', 'Зачувај ја картичката за обновување')}</span>${tgl(true)}</div>
  ${btn('primary', `${icon('lock', 16)}${L('Pay', 'Плати')} ${money(2400)}`, 'full')}
  <span class="caption muted center-t">${L('Card payments by Stripe (test mode). LiftArena never sees your card number.', 'Плаќање со картичка преку Stripe (тест-режим). LiftArena никогаш не го гледа бројот на картичката.')}</span></div>` });

const bDone = () => ms(`<div class="col center g5 welcome">
  <span class="big-ic ok">${icon('check', 48)}</span>
  <div class="h display center-t">${L("You're all set!", 'Сè е подготвено!')}</div>
  <div class="body secondary center-t">${L('Monthly with trainer is active until 31 Jan. Marko will see you on the floor.', 'Месечна со тренер е активна до 31 јан. Марко ќе ве чека во салата.')}</div>
  <div class="card g2 full-w"><div class="row between"><span class="body secondary">${L('Paid', 'Платено')}</span><span class="body-strong">${money(2400)}</span></div><div class="row between"><span class="body secondary">${L('Receipt', 'Сметка')}</span><span class="body">#IP-2026-0412</span></div><div class="caption muted">${L('A copy was sent to ana@example.com', 'Копија е испратена на ana@example.com')}</div></div>
  </div><div class="col g3 bottom-stack">${btn('primary', `${icon('qr', 18)}${L('Show my QR code', 'Покажи QR-код')}`, 'full')}${btn('ghost', L('Go to home', 'Кон почетна'), 'full')}</div>`);

const rc = (d, t, a, m) => `<div class="lrow"><div class="grow"><div class="body-strong">${t}</div><div class="caption muted">${d}</div></div><div class="col end g1"><span class="body-strong">${a}</span>${m}</div><span class="row-ic">${icon('download', 18)}</span></div>`;
const bReceipts = () => ms(`${back(L('Profile', 'Профил'))}<div class="h heading1">${L('Receipts', 'Сметки')}</div>
  <div class="overline muted">${L('December 2026', 'Декември 2026')}</div>
  <div class="list">${rc(L('1 Dec · #IP-2026-0412', '1 дек. · #IP-2026-0412'), L('Monthly with trainer', 'Месечна со тренер'), money(2400), badge('neutral', L('Card', 'Картичка')))}${rc(L('3 Dec · #IP-2026-0431', '3 дек. · #IP-2026-0431'), L('Protein bar, water', 'Протеинско чоколадо, вода'), money(250), badge('neutral', L('Cash', 'Готовина')))}</div>
  <div class="overline muted">${L('November 2026', 'Ноември 2026')}</div>
  <div class="list">${rc(L('1 Nov · #IP-2026-0318', '1 ное. · #IP-2026-0318'), L('Monthly with trainer', 'Месечна со тренер'), money(2400), badge('neutral', L('Card', 'Картичка')))}${rc(L('2 Nov · #IP-2026-0301', '2 ное. · #IP-2026-0301'), L('Joining fee', 'Такса за зачленување'), money(500), badge('neutral', L('Bank transfer', 'Банкарски трансфер')))}</div>
  <div class="caption muted">${L('Product purchases at the desk say "Not a fiscal receipt".', 'Купувањата на рецепција имаат ознака „Не е фискална сметка“.')}</div>`, { tab: 4 });

const bProfile = () => ms(`<div class="row g4">${avatar('AP', 64)}<div class="grow"><div class="h heading2">${L('Ana Petrovska', 'Ана Петровска')}</div><div class="caption muted">ana@example.com</div></div></div>
  <div class="col g2"><span class="label">${L('View', 'Приказ')}</span>${seg([L('Staff', 'Персонал'), L('Member', 'Член')], 1)}<span class="caption muted">${L('You are a trainer and a member at Iron Peak.', 'Вие сте тренер и член во Iron Peak.')}</span></div>
  <div class="list">${settingRow('user', L('Personal details', 'Лични податоци'), L('Name, phone, photo, emergency contact', 'Име, телефон, фотографија, контакт за итни случаи'))}${settingRow('globe', L('Language', 'Јазик'), 'Македонски')}${settingRow('eye', L('Appearance', 'Изглед'), L('System (dark)', 'Системски (темен)'))}</div>
  <div class="list">${settingRow('tag', L('My membership', 'Моја членарина'), L('Monthly with trainer', 'Месечна со тренер'))}${settingRow('receipt', L('Receipts', 'Сметки'), '')}${settingRow('file', L('Waiver', 'Изјава'), L('Signed 2 Nov 2026 · PDF', 'Потпишана 2 ное. 2026 · PDF'))}</div>
  <div class="list">${settingRow('phone', L('Logged-in devices', 'Најавени уреди'), L('2 devices', '2 уреди'))}${settingRow('logout', L('Log out', 'Одјава'), '', '')}${settingRow('trash', `<span class="st-danger">${L('Delete account', 'Избриши профил')}</span>`, L('Your history stays anonymous for the gym', 'Историјата останува анонимна за теретаната'), '')}</div>`, { tab: 4 });

// ---------- mobile: states ----------
const statusCard = (tone, ic, title, text, action, extra = '') => `<div class="card st-card st-${tone}-card"><div class="row g3 top"><span class="st-ic b-${tone}">${icon(ic, 20)}</span><div class="grow col g1"><div class="heading3">${title}</div><div class="body secondary">${text}</div></div></div>${action}${extra}</div>`;
const cNoMembership = (g) => ms(`${homeHead(g)}${occ()}${statusCard('info', 'tag', L("You don't have an active membership", 'Немате активна членарина'), L('Buy an offer to check in and book classes.', 'Купете понуда за да се пријавувате и резервирате часови.'), btn('primary', L('See offers', 'Види понуди'), 'full'), `<span class="caption muted center-t">${L('You can also pay cash at the front desk.', 'Може да платите и во готово на рецепција.')}</span>`)}`, { tab: 0 });
const cWaiver = (g) => ms(`${homeHead(g)}${occ()}${statusCard('warning', 'file', L('Sign the waiver to check in', 'Потпишете ја изјавата за да се пријавите'), L('Iron Peak needs your signature before your first visit. It takes a minute.', 'Iron Peak бара ваш потпис пред првата посета. Трае една минута.'), btn('primary', L('Sign now', 'Потпиши сега'), 'full'))}`, { tab: 0 });
const cOverdue = (g) => ms(`${homeHead(g)}${statusCard('danger', 'card', L('Payment failed', 'Плаќањето не успеа'), L("We couldn't charge your card for December. You can still train until 10 Dec.", 'Не успеавме да ја наплатиме картичката за декември. Може да тренирате до 10 дек.'), btn('primary', L('Update card', 'Ажурирај картичка'), 'full'))}${occ()}`, { tab: 0 });
const cNoPlan = () => ms(`<div class="col center g1"><div class="h heading1">${L('Check-in', 'Пријава')}</div><div class="caption muted">Iron Peak · ${L('Center', 'Центар')}</div></div>
  <div class="card col center g3 noplan"><span class="big-ic warn">${icon('alert', 40)}</span><div class="heading2 center-t">${L('No valid membership', 'Нема важечка членарина')}</div><div class="body secondary center-t">${L('Your Monthly plan expired on 30 Nov. Renew it to get your check-in code.', 'Вашата месечна членарина истече на 30 ное. Обновете ја за да добиете код за пријава.')}</div>${btn('primary', L('Renew Monthly', 'Обнови месечна'), 'full')}${btn('secondary', L('See all offers', 'Сите понуди'), 'full')}</div>
  <span class="caption muted center-t">${L('The front desk can also sell you an offer.', 'Понуда може да купите и на рецепција.')}</span>`, { tab: 2, ccls: 'center-col' });
const sk = (w, h = 14, r = 6) => `<span class="sk" style="width:${w};height:${h}px;border-radius:${r}px"></span>`;
const cLoading = () => ms(`<div class="row g3">${sk('40px', 40, 10)}<div class="col g2 grow">${sk('40%')}${sk('25%', 10)}</div></div>
  <div class="card g3">${sk('30%', 10)}${sk('50%', 32)}${sk('100%', 8)}</div>
  <div class="card g3">${sk('35%', 10)}${sk('60%', 18)}${sk('80%', 12)}${sk('100%', 6)}${sk('100%', 6)}</div>
  ${sk('30%', 20)}<div class="card g3">${sk('25%', 16)}${sk('70%', 12)}${sk('40%', 10)}</div>`, { tab: 0 });
const cOffline = (g) => ms(`<div class="banner b-neutral">${icon('wifiOff', 18)}<span class="caption grow">${L("You're offline. Showing data from 18:02.", 'Нема интернет. Прикажани се податоци од 18:02.')}</span></div>${homeHead(g)}${occ(true)}
  <div class="card"><div class="row between"><span class="overline muted">${L('My membership', 'Моја членарина')}</span>${badge('success', L('Active', 'Активна'))}</div><div class="heading3">${L('Monthly with trainer', 'Месечна со тренер')}</div><div class="caption secondary">${L('Valid until 31 Dec', 'Важи до 31 дек.')}</div></div>
  <div class="banner b-success">${icon('qr', 18)}<span class="caption">${L('Your QR code works offline.', 'QR-кодот работи и без интернет.')}</span></div>`, { tab: 0 });
const cError = () => ms(`<div class="h heading1">${L('Schedule', 'Распоред')}</div><div class="col center g4 welcome">
  <span class="big-ic err">${icon('triangle', 40)}</span><div class="heading2 center-t">${L("We couldn't load the schedule", 'Распоредот не можеше да се вчита')}</div>
  <div class="body secondary center-t">${L('The server took too long to answer. Check your connection and try again.', 'Серверот не одговори навреме. Проверете ја врската и обидете се повторно.')}</div>
  ${btn('primary', `${icon('refresh', 18)}${L('Try again', 'Обиди се повторно')}`)}<span class="caption muted">${L('Error ID', 'Ознака на грешка')}: 4bf6-18d6</span></div>`, { tab: 1 });
const cSuspended = (g) => ms(`${homeHead(g)}<div class="col center g4 welcome"><span class="big-ic">${icon('building', 40)}</span>
  <div class="heading2 center-t">${L('Iron Peak is unavailable right now', 'Iron Peak моментално не е достапна')}</div>
  <div class="body secondary center-t">${L("The gym's LiftArena account is paused. Your membership and history are safe.", 'LiftArena профилот на теретаната е паузиран. Вашата членарина и историја се безбедни.')}</div>
  ${btn('secondary', `${icon('phone', 18)}${L('Call the gym', 'Јавете се во теретаната')}`)}</div>`, { tab: 0 });

// ---------- web shells ----------
function web(g, active, title, body, o = {}) {
  return `<div class="screen web ${o.cls || ''}">${sidebar(g, active)}<main class="w-main">${topbar(title)}${o.banner || ''}<div class="w-body ${o.bcls || ''}">${body}</div></main>${o.overlay || ''}</div>`;
}
const dialog = (title, body, actions, w = 520) => `<div class="overlay"><div class="dialog" style="width:${w}px"><div class="row between"><span class="heading2">${title}</span>${icon('x', 22, 'muted')}</div>${body}<div class="row g3 end-row">${actions}</div></div></div>`;
const wizSteps = () => [L('Gym details', 'Податоци'), L('Branding', 'Бренд'), L('Location & hours', 'Локација и време'), L('Services & offers', 'Услуги и понуди'), L('Payments', 'Плаќања'), L('Waiver', 'Изјава'), L('Staff', 'Персонал')];
function wiz(step, title, sub, body, side = '') {
  const steps = wizSteps();
  return `<div class="screen web onboard brand-lift"><div class="ob-top row between"><div class="row g3"><span class="logo">LA</span><span class="heading3">LiftArena</span></div><span class="caption muted">${L('Trial: 14 days left · no card needed', 'Проба: уште 14 дена · без картичка')}</span></div>
  <div class="stepper">${steps.map((s, i) => `<div class="st ${i < step ? 'st-done' : ''} ${i === step ? 'st-on' : ''}"><span class="st-n">${i < step ? icon('check', 14) : i + 1}</span><span class="caption">${s}</span></div>`).join('<span class="st-line"></span>')}</div>
  <div class="ob-body"><div class="card ob-form g5"><div><div class="h heading1">${title}</div><div class="body secondary">${sub}</div></div>${body}
  <div class="row between">${btn('ghost', L('Back', 'Назад'))}<div class="row g3">${step > 2 ? btn('ghost', L('Skip for now', 'Прескокни')) : ''}${btn('primary', step === 6 ? L('Go to dashboard', 'Кон контролната табла') : L('Continue', 'Продолжи'))}</div></div></div>${side}</div></div>`;
}
const tbl = (heads, rows) => `<table class="tbl"><tr>${heads.map((h) => `<th>${h}</th>`).join('')}</tr>${rows.map((r) => `<tr>${r.map((c) => `<td>${c}</td>`).join('')}</tr>`).join('')}</table>`;
const person = (ini, n, sub) => `<div class="row g3">${avatar(ini, 32)}<div><div class="body-strong">${n}</div>${sub ? `<div class="caption muted">${sub}</div>` : ''}</div></div>`;
const chip = (t, on) => `<span class="chip ${on ? 'chip-on' : ''}">${t}</span>`;

// ---------- web: public & onboarding ----------
const plan = (name, price, feats, pop) => `<div class="card price ${pop ? 'pick-on' : ''} g3"><div class="row between"><span class="heading2">${name}</span>${pop ? badge('brand', L('Most popular', 'Најпопуларен')) : ''}</div><div class="row g2 base"><span class="display">${price}</span><span class="body muted">${L('/ month', '/ месец')}</span></div>${feats.map((f) => `<div class="row g2">${chk()}<span class="body">${f}</span></div>`).join('')}${btn(pop ? 'primary' : 'secondary', L('Start free trial', 'Започни бесплатна проба'), 'full')}</div>`;
const dLanding = () => `<div class="screen web brand-lift land"><div class="land-nav row between"><div class="row g3"><span class="logo">LA</span><span class="heading3">LiftArena</span></div><div class="row g6"><span class="label secondary">${L('Features', 'Можности')}</span><span class="label secondary">${L('Pricing', 'Цени')}</span><span class="label secondary">${L('Log in', 'Најава')}</span>${btn('primary', L('Start free trial', 'Започни бесплатна проба'), 'sm')}</div></div>
  <div class="land-hero row g6"><div class="col g4 grow"><span class="overline link">${L('Gym management for North Macedonia', 'Управување со теретани за Македонија')}</span><div class="land-h">${L('Run your gym. Members book, pay and check in from their phone.', 'Водете ја теретаната. Членовите резервираат, плаќаат и се пријавуваат од телефон.')}</div><div class="body-l secondary">${L('Your offers, your prices in MKD, your brand. Cash and card. 14 days free, no card needed.', 'Ваши понуди, ваши цени во денари, ваш бренд. Готовина и картичка. 14 дена бесплатно, без картичка.')}</div><div class="row g3">${btn('primary', L('Start free trial', 'Започни бесплатна проба'))}${btn('secondary', L('See a demo gym', 'Види демо теретана'))}</div></div></div>
  <div class="land-plans"><div class="row between"><span class="heading1">${L('Simple pricing', 'Едноставни цени')}</span>${seg([L('Monthly', 'Месечно'), L('Yearly · 2 months free', 'Годишно · 2 месеци бесплатно')], 0)}</div>
  <div class="three">${plan('Starter', '1.990', [L('1 location', '1 локација'), L('Up to 200 active members', 'До 200 активни членови'), L('Basic analytics', 'Основна аналитика')])}${plan('Pro', '3.990', [L('Up to 3 locations', 'До 3 локации'), L('Up to 1,000 members', 'До 1.000 членови'), L('300 SMS / month, full analytics', '300 SMS / месец, целосна аналитика')], true)}${plan('Business', '7.990', [L('Unlimited locations', 'Неограничени локации'), L('Unlimited members', 'Неограничени членови'), L('1,000 SMS / month', '1.000 SMS / месец')])}</div>
  <span class="caption muted">${L('Prices in MKD. No fees on your members\' payments.', 'Цените се во денари. Без провизија на плаќањата на членовите.')}</span></div></div>`;

const dPublic = () => `<div class="screen web brand-zen pub"><div class="pub-nav row between"><div class="row g3"><span class="logo">ZF</span><span class="h heading2">Zen Flow</span></div>${btn('primary', `${icon('phone', 18)}${L('Get the app', 'Преземи ја апликацијата')}`)}</div>
  <div class="pub-hero"><div class="h land-h inv-t">${L('Yoga, pilates and strength in Karposh', 'Јога, пилатес и сила во Карпош')}</div><div class="body-l inv-t2">${L('Book classes and check in with the LiftArena app.', 'Резервирајте часови и пријавувајте се со апликацијата LiftArena.')}</div></div>
  <div class="pub-cols">
  <div class="card g3"><span class="heading3">${L('Location & hours', 'Локација и работно време')}</span><div class="row g2">${icon('pin', 18, 'muted')}<span class="body">${L('Partizanska 12, Skopje', 'Партизанска 12, Скопје')}</span></div>${[[L('Mon–Fri', 'Пон–Пет'), '07:00–22:00'], [L('Saturday', 'Сабота'), '09:00–20:00'], [L('Sunday', 'Недела'), '09:00–14:00']].map(([d, h]) => `<div class="row between"><span class="body secondary">${d}</span><span class="body">${h}</span></div>`).join('')}</div>
  <div class="card g3"><span class="heading3">${L('Offers', 'Понуди')}</span>${[[L('Monthly', 'Месечна'), 1800], [L('Yoga 8 classes', 'Јога 8 часа'), 2200], [L('Unlimited classes', 'Неограничени часови'), 3200]].map(([n, p]) => `<div class="row between"><span class="body">${n}</span><span class="body-strong">${money(p)}</span></div>`).join('')}<span class="caption muted">${L('Buy in the app or at the front desk', 'Купете во апликацијата или на рецепција')}</span></div>
  <div class="card g3"><span class="heading3">${L("Today's classes", 'Денешни часови')}</span>${[['07:30', L('Morning yoga', 'Утринска јога'), L('Ivana', 'Ивана')], ['12:00', 'Pilates', L('Mila', 'Мила')], ['18:30', L('Strength basics', 'Основи на сила'), L('Elena', 'Елена')]].map(([t, n, tr]) => `<div class="row g3"><span class="label w48">${t}</span><div><div class="body-strong">${n}</div><div class="caption muted">${tr}</div></div></div>`).join('')}</div>
  <div class="card g3"><span class="heading3">${L('Trainers', 'Тренери')}</span>${[['IR', L('Ivana Ristova', 'Ивана Ристова'), L('Yoga', 'Јога')], ['MK', L('Mila Koneska', 'Мила Конеска'), 'Pilates'], ['ES', L('Elena Stojanova', 'Елена Стојанова'), L('Strength', 'Сила')]].map(([i, n, s]) => person(i, n, s)).join('')}</div>
  </div><div class="pub-foot caption muted center-t">${L('Powered by LiftArena', 'Овозможено од LiftArena')}</div></div>`;

const dLogin = () => `<div class="screen web brand-lift split"><div class="split-l col g4"><span class="logo lg inv">LA</span><div class="land-h inv-t">${L('Welcome back to LiftArena', 'Добредојдовте назад во LiftArena')}</div><div class="body-l inv-t2">${L('For gym owners, managers and front desk.', 'За сопственици, менаџери и рецепција.')}</div></div>
  <div class="split-r"><div class="col g4 w400"><div class="h heading1">${L('Log in', 'Најава')}</div>${field(L('Email', 'Е-пошта'), 'vasil@zenflow.mk', { icon: 'mail' })}${field(L('Password', 'Лозинка'), '••••••••••', { icon: 'lock', state: 'error', help: L('Wrong email or password. 3 attempts left before a 1-minute pause.', 'Погрешна е-пошта или лозинка. Уште 3 обиди пред пауза од 1 минута.'), right: icon('eye', 18, 'muted') })}<span class="label link">${L('Forgot password?', 'Ја заборавивте лозинката?')}</span>${btn('primary', L('Log in', 'Најава'), 'full')}<span class="body secondary center-t">${L('New gym?', 'Нова теретана?')} <span class="link body-strong">${L('Start a free trial', 'Започнете бесплатна проба')}</span></span></div></div></div>`;

const ob1 = () => wiz(0, L('Tell us about your gym', 'Кажете ни за вашата теретана'), L('You can change all of this later in Settings.', 'Сè ова може да го смените подоцна во Поставки.'), `
  ${field(L('Gym name', 'Име на теретаната'), 'Zen Flow')}
  ${field(L('Web address', 'Веб-адреса'), 'zen-flow', { state: 'focus', right: badge('success', L('Available', 'Слободно')), help: L('Your public page: …/g/zen-flow (Latin letters, numbers and dashes)', 'Јавна страница: …/g/zen-flow (латиница, бројки и цртички)') })}
  <div class="three">${select(L('Time zone', 'Часовна зона'), 'Europe/Skopje')}${select(L('Currency', 'Валута'), 'MKD')}${select(L('Default language', 'Основен јазик'), 'Македонски')}</div>`);
const hoursRow = (d, o, c, closed) => `<div class="row g4 hours"><span class="body w120">${d}</span>${closed ? `<span class="body muted grow">${L('Closed', 'Затворено')}</span>` : `<span class="field-sm w96">${o}</span><span class="muted">–</span><span class="field-sm w96">${c}</span><span class="grow"></span>`}${tgl(!closed)}</div>`;
const ob3 = () => wiz(2, L('Your first location', 'Вашата прва локација'), L('Add more locations later (Pro and Business plans).', 'Додадете повеќе локации подоцна (планови Pro и Business).'), `
  <div class="grid2">${field(L('Location name', 'Име на локацијата'), L('Karposh', 'Карпош'))}${field(L('Max people at once', 'Максимум луѓе истовремено'), '80', { help: L('Used for the live occupancy bar', 'За приказот на гужвата во живо') })}</div>
  ${field(L('Address', 'Адреса'), L('Partizanska 12, 1000 Skopje', 'Партизанска 12, 1000 Скопје'), { icon: 'pin' })}
  <div class="col g2"><span class="label">${L('Opening hours', 'Работно време')}</span>${hoursRow(L('Mon – Fri', 'Пон – Пет'), '07:00', '22:00')}${hoursRow(L('Saturday', 'Сабота'), '09:00', '20:00')}${hoursRow(L('Sunday', 'Недела'), '', '', true)}</div>`);
const tplCard = (t, d, on) => `<div class="pick col top g2 ${on ? 'pick-on' : ''}"><div class="row g3"><span class="radio ${on ? 'radio-on' : ''}"></span><span class="body-strong">${t}</span></div><span class="caption muted">${d}</span></div>`;
const ob4 = () => wiz(3, L('Start from a template', 'Започнете од шаблон'), L('Everything is editable. Delete what you don\'t offer.', 'Сè може да се менува. Избришете го она што не го нудите.'), `
  <div class="three">${tplCard(L('Typical gym', 'Класична теретана'), L('Gym access, semi-personal and personal training', 'Пристап, полуперсонален и персонален тренинг'), true)}${tplCard(L('Studio', 'Студио'), L('Group classes and class packs', 'Групни часови и пакети часови'))}${tplCard(L('Start empty', 'Празно'), L('Build everything yourself', 'Направете сè сами'))}</div>
  ${tbl([L('Offer', 'Понуда'), L('Includes', 'Вклучува'), L('Price', 'Цена'), ''], [[`<span class="body-strong">${L('Monthly', 'Месечна')}</span>`, L('Gym access · unlimited', 'Пристап · неограничено'), `<span class="field-sm">${money(1800)}</span>`, icon('more', 18, 'muted')], [`<span class="body-strong">${L('Monthly with trainer', 'Месечна со тренер')}</span>`, L('Gym access + semi-personal · unlimited', 'Пристап + полуперсонален · неограничено'), `<span class="field-sm">${money(2400)}</span>`, icon('more', 18, 'muted')], [`<span class="body-strong">${L('PT 12 sessions', 'ПТ 12 термини')}</span>`, L('Personal training · 12 in 30 days', 'Персонален тренинг · 12 за 30 дена'), `<span class="field-sm">${money(6000)}</span>`, icon('more', 18, 'muted')], [`<span class="body-strong">${L('Day pass', 'Дневна карта')}</span>`, L('Gym access · 1 day', 'Пристап · 1 ден'), `<span class="field-sm">${money(300)}</span>`, icon('more', 18, 'muted')]])}`);
const ob5 = () => wiz(4, L('How will members pay?', 'Како ќе плаќаат членовите?'), L('You can use both, and change this later.', 'Може да ги користите двете и да смените подоцна.'), `
  <div class="pick col top g3 pick-on"><div class="row between full-w"><div class="row g3"><span class="row-ic">${icon('card', 22)}</span><span class="heading3">${L('Card payments with Stripe', 'Плаќање со картичка преку Stripe')}</span></div>${tgl(true)}</div><span class="body secondary">${L('Members pay in the app; renewals are charged automatically. Money goes straight to your Stripe account.', 'Членовите плаќаат во апликацијата; обновувањата се наплатуваат автоматски. Парите одат директно на вашата Stripe сметка.')}</span>${btn('primary', L('Connect Stripe', 'Поврзи Stripe'))}</div>
  <div class="pick col top g3 pick-on"><div class="row between full-w"><div class="row g3"><span class="row-ic">${icon('cash', 22)}</span><span class="heading3">${L('Cash and bank transfer', 'Готовина и банкарски трансфер')}</span></div>${tgl(true)}</div><span class="body secondary">${L('Front desk records the payment. Members get a reminder before a manual plan ends.', 'Рецепцијата го евидентира плаќањето. Членовите добиваат потсетник пред да истече.')}</span></div>
  <div class="banner b-info">${icon('info', 18)}<span class="body">${L('LiftArena takes no fee from member payments.', 'LiftArena не зема провизија од плаќањата на членовите.')}</span></div>`);
const ob6 = () => wiz(5, L('Your waiver', 'Ваша изјава'), L('Members sign it in the app before their first visit.', 'Членовите ја потпишуваат во апликацијата пред првата посета.'), `
  ${field(L('Title', 'Наслов'), L('Liability waiver', 'Изјава за одговорност'))}
  <div class="editor"><div class="ed-bar row g3">${icon('bold', 18)}${icon('list', 18)}<span class="caption muted grow">${L('Template · edit to match your gym', 'Шаблон · прилагодете го')}</span></div><div class="ed-body body">${L('I confirm that I am in good health and able to exercise. I will follow the instructions of the staff…', 'Потврдувам дека сум со добро здравје и можам да вежбам. Ќе ги следам упатствата на персоналот…')}<br><br>${L('Members under 18 need a parent or guardian to sign as well.', 'Членовите под 18 години треба да имаат потпис и од родител или старател.')}</div></div>
  <div class="row between"><div><div class="body-strong">${L('Ask members to sign again when I publish a new version', 'Барај повторно потпишување при нова верзија')}</div><div class="caption muted">${L('Check-in is blocked until they sign', 'Пријавата е блокирана додека не потпишат')}</div></div>${tgl(true)}</div>`);
const inviteRow = (e, r, l) => `<div class="row g3">${field('', e, { icon: 'mail', cls: 'grow' })}${select('', r, { cls: 'w200' })}${select('', l, { cls: 'w200' })}</div>`;
const ob7 = () => wiz(6, L('Invite your staff', 'Поканете го персоналот'), L('They get an email to join. Members don\'t need invitations.', 'Добиваат е-пошта за приклучување. На членовите не им треба покана.'), `
  ${inviteRow('marko@zenflow.mk', L('Trainer', 'Тренер'), L('Karposh', 'Карпош'))}${inviteRow('desk@zenflow.mk', L('Front desk', 'Рецепција'), L('Karposh', 'Карпош'))}${inviteRow(L('email@example.com', 'email@example.com'), L('Role', 'Улога'), L('Locations', 'Локации'))}
  <span class="label link row g2">${icon('plus', 18)}${L('Add another', 'Додај уште')}</span>`);

// ---------- web: dashboard pages ----------
const eMembers = (g) => web(g, 2, L('Members', 'Членови'), `
  <div class="row between"><div class="row g2">${chip(L('All · 340', 'Сите · 340'), true)}${chip(L('Active · 312', 'Активни · 312'))}${chip(L('Payment overdue · 6', 'Задоцнето плаќање · 6'))}${chip(L('Frozen · 4', 'Замрзнати · 4'))}${chip(L('No membership · 18', 'Без членарина · 18'))}</div><div class="row g3">${btn('secondary', `${icon('filter', 16)}${L('Filters', 'Филтри')}`, 'sm')}${btn('secondary', `${icon('download', 16)}CSV`, 'sm')}</div></div>
  <div class="card">${tbl([L('Member', 'Член'), L('Offer', 'Понуда'), L('Status', 'Статус'), L('Last check-in', 'Последна пријава'), L('Joined', 'Зачленет')], [
    [person('AP', L('Ana Petrovska', 'Ана Петровска'), '+389 70 123 456'), L('Monthly with trainer', 'Месечна со тренер'), badge('success', L('Active', 'Активна')), L('Today 18:24', 'Денес 18:24'), '02.11.2026'],
    [person('BT', L('Bojan Trajkovski', 'Бојан Трајковски'), '+389 71 555 210'), L('PT 12 sessions', 'ПТ 12 термини'), badge('success', L('Active', 'Активна')), L('Today 18:21', 'Денес 18:21'), '15.09.2026'],
    [person('GM', L('Goran Mitrevski', 'Горан Митревски'), '+389 75 300 400'), L('Monthly', 'Месечна'), badge('danger', L('Payment overdue', 'Задоцнето плаќање')), L('3 Dec', '3 дек.'), '01.03.2026'],
    [person('MJ', L('Marija Jovanovska', 'Марија Јовановска'), '+389 78 220 118'), 'Premium', badge('info', L('Frozen until 15 Dec', 'Замрзната до 15 дек.')), L('20 Nov', '20 ное.'), '11.01.2026'],
    [person('PS', L('Petar Stefanovski', 'Петар Стефановски'), '+389 70 909 090'), '—', badge('neutral', L('No membership', 'Без членарина')), L('Never', 'Никогаш'), '05.12.2026'],
    [person('SN', L('Sara Nikolova', 'Сара Николова'), '+389 72 404 404'), L('Monthly with trainer', 'Месечна со тренер'), badge('warning', L('Expires in 3 days', 'Истекува за 3 дена')), L('Today 18:19', 'Денес 18:19'), '20.06.2025']])}
  <div class="row between pager"><span class="caption muted">${L('1–20 of 340', '1–20 од 340')}</span><div class="row g2">${btn('secondary', icon('chevL', 16), 'sm')}${btn('secondary', icon('chevR', 16), 'sm')}</div></div></div>`);

const eMember = (g) => web(g, 2, L('Members', 'Членови'), `
  <div class="row between"><div class="row g4">${avatar('AP', 64)}<div class="col g1"><div class="row g3"><span class="heading1">${L('Ana Petrovska', 'Ана Петровска')}</span>${badge('success', L('Active', 'Активна'))}${badge('neutral', L('Waiver signed', 'Изјава потпишана'))}</div><span class="body secondary">ana@example.com · +389 70 123 456 · ${L('member since 2 Nov 2026', 'член од 2 ное. 2026')}</span></div></div>
  <div class="row g3">${btn('secondary', L('Check in manually', 'Рачна пријава'))}${btn('secondary', L('Record payment', 'Евидентирај плаќање'))}${btn('primary', L('Sell offer', 'Продај понуда'))}</div></div>
  <div class="utabs">${[L('Overview', 'Преглед'), L('Plans & payments', 'Понуди и плаќања'), L('Bookings', 'Резервации'), L('Check-ins', 'Пријави'), L('Waiver', 'Изјава'), L('Notes', 'Белешки')].map((t, i) => `<span class="${i === 0 ? 'ut-on' : ''}">${t}</span>`).join('')}</div>
  <div class="two">
   <div class="col g4"><div class="card g2"><div class="row between"><span class="heading3">${L('Monthly with trainer', 'Месечна со тренер')}</span>${badge('success', L('Active', 'Активна'))}</div><span class="body secondary">${money(2400)} / ${L('month', 'месец')} · ${L('card', 'картичка')} · ${L('renews 1 Jan', 'се обновува 1 јан.')} · ${L('trainer Marko Ilievski', 'тренер Марко Илиевски')}</span><div class="usage"><div class="row between"><span class="label">${L('Sauna', 'Сауна')}</span><span class="caption muted">${L('3 of 4 left', 'уште 3 од 4')}</span></div><div class="bar thin"><span style="width:75%"></span></div></div><div class="row g3">${btn('secondary', `${icon('snow', 16)}${L('Freeze', 'Замрзни')}`, 'sm')}${btn('secondary', L('Change trainer', 'Смени тренер'), 'sm')}</div></div>
   <div class="card g2"><span class="heading3">${L('Recent payments', 'Последни плаќања')}</span>${tbl([L('Date', 'Датум'), L('For', 'За'), L('Method', 'Начин'), L('Amount', 'Износ')], [['01.12.2026', L('Monthly with trainer', 'Месечна со тренер'), badge('neutral', L('Card', 'Картичка')), money(2400)], ['03.12.2026', L('Protein bar, water', 'Протеинско чоколадо, вода'), badge('neutral', L('Cash', 'Готовина')), money(250)]])}</div></div>
   <div class="col g4"><div class="card g2"><span class="heading3">${L('Check-ins', 'Пријави')}</span>${[[L('Today 18:24', 'Денес 18:24'), 'success', L('Allowed', 'Дозволено')], [L('Yesterday 07:12', 'Вчера 07:12'), 'success', L('Allowed', 'Дозволено')], [L('3 Dec 19:40', '3 дек. 19:40'), 'danger', L('Code expired', 'Истечен код')]].map(([t, tone, r]) => `<div class="row between"><span class="body">${t}</span>${badge(tone, r)}</div>`).join('')}</div>
   <div class="card g2"><div class="row between"><span class="heading3">${L('Notes', 'Белешки')}</span><span class="caption muted">${L('Staff only', 'Само за персонал')}</span></div><div class="body secondary">${L('Knee injury in 2025: no deep squats. (Marko, 4 Nov)', 'Повреда на колено во 2025: без длабоки чучњеви. (Марко, 4 ное.)')}</div></div></div></div>`);

const eSell = (g) => web(g, 1, L('Front desk', 'Рецепција'), `
  ${field('', L('ana pe', 'ана пе'), { icon: 'search', state: 'focus' })}
  <div class="card">${tbl([L('Member', 'Член'), L('Status', 'Статус'), ''], [[person('AP', L('Ana Petrovska', 'Ана Петровска'), '+389 70 123 456'), badge('neutral', L('No membership', 'Без членарина')), `<div class="row g2">${btn('secondary', L('Check in', 'Пријави'), 'sm')}${btn('primary', L('Sell offer', 'Продај понуда'), 'sm')}</div>`], [person('AP', L('Ana Peševska', 'Ана Пешевска'), '+389 77 100 200'), badge('success', L('Active', 'Активна')), btn('secondary', L('Check in', 'Пријави'), 'sm')]])}</div>`,
  { overlay: dialog(L('Sell an offer to Ana Petrovska', 'Продај понуда на Ана Петровска'), `${select(L('Offer', 'Понуда'), `${L('Monthly', 'Месечна')} · ${money(1800)}`)}<div class="grid2">${field(L('Starts', 'Почнува'), '07.12.2026', { icon: 'calendar' })}${field(L('Ends', 'Завршува'), '06.01.2027', { icon: 'calendar' })}</div>
  <div class="col g2"><span class="label">${L('Payment', 'Плаќање')}</span>${seg([L('Cash', 'Готовина'), L('Bank transfer', 'Банкарски трансфер'), L('Card terminal', 'POS-терминал')], 0)}</div>
  <div class="grid2">${field(L('Received', 'Примено'), money(2000), { state: 'focus' })}<div class="col g2"><span class="label">${L('Change', 'Кусур')}</span><div class="change display">${money(200)}</div></div></div>`, `${btn('ghost', L('Cancel', 'Откажи'))}${btn('primary', L('Record sale', 'Евидентирај продажба'))}`, 560) });

const kindBadge = (k) => badge({ Access: 'neutral', Class: 'info', SemiPersonal: 'success', Appointment: 'warning', Facility: 'neutral' }[k], { Access: L('Access', 'Пристап'), Class: L('Class', 'Час'), SemiPersonal: L('Semi-personal', 'Полуперсонален'), Appointment: L('Appointment', 'Термин'), Facility: L('Facility', 'Простор') }[k]);
const catTabs = (on) => `<div class="utabs">${[L('Services', 'Услуги'), L('Offers', 'Понуди'), L('Promo codes', 'Промо-кодови')].map((t, i) => `<span class="${i === on ? 'ut-on' : ''}">${t}</span>`).join('')}</div>`;
const eServices = (g) => web(g, 4, L('Catalog', 'Каталог'), `<div class="row between">${catTabs(0)}${btn('primary', `${icon('plus', 16)}${L('New service', 'Нова услуга')}`, 'sm')}</div>
  <div class="card">${tbl([L('Service', 'Услуга'), L('Kind', 'Вид'), L('How it works', 'Како функционира'), L('Used in offers', 'Во понуди'), L('Active', 'Активна')], [
    [`<span class="body-strong">${L('Gym access', 'Пристап до салата')}</span>`, kindBadge('Access'), L('Scan in at the entrance', 'Скенирање на влез'), '4', tgl(true)],
    [`<span class="body-strong">${L('Semi-personal training', 'Полуперсонален тренинг')}</span>`, kindBadge('SemiPersonal'), L('Any time the trainer works · max 10 per trainer', 'Кога работи тренерот · макс. 10 по тренер'), '1', tgl(true)],
    [`<span class="body-strong">${L('Personal training', 'Персонален тренинг')}</span>`, kindBadge('Appointment'), L('60 min · trainer approves first', '60 мин · тренерот прво одобрува'), '2', tgl(true)],
    [`<span class="body-strong">${L('Group classes', 'Групни часови')}</span>`, kindBadge('Class'), L('Booked sessions with capacity and waitlist', 'Резервирани часови со капацитет и листа на чекање'), '2', tgl(true)],
    [`<span class="body-strong">${L('Sauna', 'Сауна')}</span>`, kindBadge('Facility'), L('Walk-in · recorded at the sauna kiosk', 'Без резервација · евидентира киоскот'), '1', tgl(true)],
    [`<span class="body-strong">${L('Massage', 'Масажа')}</span>`, kindBadge('Appointment'), L('30 or 60 min · instant booking', '30 или 60 мин · веднаш резервирано'), '1', tgl(false)]])}</div>`);

const entRow = (s, t, n) => `<tr><td class="body-strong">${s}</td><td><span class="field-sm w160 row between">${t}${icon('chevD', 14, 'muted')}</span></td><td>${n ? `<span class="field-sm w96">${n}</span>` : '<span class="muted">—</span>'}</td><td>${icon('trash', 18, 'muted')}</td></tr>`;
const eOffer = (g) => web(g, 4, L('Catalog', 'Каталог'), `<div class="row g2 secondary">${icon('chevL', 18)}<span class="label">${L('Offers', 'Понуди')}</span></div>
  <div class="ofb"><div class="card g4"><span class="heading2">${L('Offer builder', 'Креирање понуда')}</span>
   <div class="grid2">${field(L('Name', 'Име'), 'Premium')}${field(L('Price', 'Цена'), money(3500))}</div>
   <div class="grid2"><div class="col g2"><span class="label">${L('Billing', 'Наплата')}</span>${seg([L('Every month', 'Секој месец'), L('One-time', 'Еднократно')], 0)}</div>${select(L('Valid at', 'Важи во'), L('All locations', 'Сите локации'))}</div>
   <div class="col g2"><span class="label">${L('Included services and limits', 'Вклучени услуги и ограничувања')}</span>
   <table class="tbl"><tr><th>${L('Service', 'Услуга')}</th><th>${L('Allowance', 'Ограничување')}</th><th>${L('Amount', 'Количина')}</th><th></th></tr>${entRow(L('Gym access', 'Пристап до салата'), L('Unlimited', 'Неограничено'))}${entRow(L('Group classes', 'Групни часови'), L('Per month', 'Месечно'), '8')}${entRow(L('Sauna', 'Сауна'), L('Per month', 'Месечно'), '4')}${entRow(L('Massage', 'Масажа'), L('Per month', 'Месечно'), '1')}</table>
   <span class="label link row g2">${icon('plus', 16)}${L('Add service', 'Додај услуга')}</span></div>
   <div class="three">${field(L('Minimum commitment', 'Минимална обврска'), L('3 months', '3 месеци'))}${field(L('Freeze days per year', 'Денови замрзнување годишно'), '30')}${field(L('Joining fee', 'Такса за зачленување'), money(500))}</div>
   <div class="row between"><span class="caption muted">${L('Price changes apply to new purchases; current members keep their price.', 'Промената на цената важи за нови купувања; сегашните членови ја задржуваат цената.')}</span><div class="row g3">${btn('secondary', L('Save draft', 'Зачувај нацрт'))}${btn('primary', L('Publish', 'Објави'))}</div></div></div>
  <div class="col g3"><span class="overline muted">${L('Members see', 'Членовите гледаат')}</span>${offerCard('Premium', money(3500), L('/ month', '/ месец'), L('Gym · 8 group classes · sauna 4× · massage 1×', 'Теретана · 8 групни часа · сауна 4× · масажа 1×'))}</div></div>`);

const ePromo = (g) => web(g, 4, L('Catalog', 'Каталог'), `<div class="row between">${catTabs(2)}${btn('primary', `${icon('plus', 16)}${L('New promo code', 'Нов промо-код')}`, 'sm')}</div>
  <div class="card">${tbl([L('Code', 'Код'), L('Discount', 'Попуст'), L('Duration', 'Траење'), L('Offers', 'Понуди'), L('Used', 'Искористено'), L('Expires', 'Истекува'), L('Status', 'Статус')], [
    ['<span class="mono">NEWYEAR26</span>', '20%', L('First 3 months', 'Првите 3 месеци'), L('Monthly, Premium', 'Месечна, Premium'), '12 / 50', '31.01.2027', badge('success', L('Active', 'Активен'))],
    ['<span class="mono">STUDENT</span>', money(300), L('Every month', 'Секој месец'), L('Monthly', 'Месечна'), '41', '—', badge('success', L('Active', 'Активен'))],
    ['<span class="mono">BLACKFRIDAY</span>', '30%', L('Once', 'Еднаш'), L('All offers', 'Сите понуди'), '50 / 50', '30.11.2026', badge('neutral', L('Used up', 'Искористен'))]])}</div>`);

const eStaff = (g) => web(g, 5, L('Staff', 'Персонал'), `<div class="row between"><span class="body secondary">${L('6 people · 1 invitation pending', '6 лица · 1 покана на чекање')}</span>${btn('primary', `${icon('plus', 16)}${L('Invite', 'Покани')}`, 'sm')}</div>
  <div class="card">${tbl([L('Name', 'Име'), L('Roles', 'Улоги'), L('Locations', 'Локации'), L('Status', 'Статус')], [
    [person('VT', 'Vasil T.', 'vasil@ironpeak.mk'), badge('brand', L('Owner', 'Сопственик')), L('All', 'Сите'), badge('success', L('Active', 'Активен'))],
    [person('MI', L('Marko Ilievski', 'Марко Илиевски'), 'marko@ironpeak.mk'), `<div class="row g2">${badge('neutral', L('Trainer', 'Тренер'))}${badge('neutral', L('Member', 'Член'))}</div>`, L('Center', 'Центар'), badge('success', L('Active', 'Активен'))],
    [person('ES', L('Elena Stojanova', 'Елена Стојанова'), 'elena@ironpeak.mk'), badge('neutral', L('Trainer', 'Тренер')), L('Center, East', 'Центар, Исток'), badge('success', L('Active', 'Активен'))],
    [person('KD', L('Kristina Dimova', 'Кристина Димова'), 'kristina@ironpeak.mk'), badge('neutral', L('Front desk', 'Рецепција')), L('Center', 'Центар'), badge('success', L('Active', 'Активен'))],
    [person('?', 'jovan@ironpeak.mk', ''), badge('neutral', L('Specialist', 'Специјалист')), L('Center', 'Центар'), badge('warning', L('Invited · expires in 6 days', 'Поканет · истекува за 6 дена'))]])}</div>`,
  { overlay: dialog(L('Invite staff', 'Покани персонал'), `${field(L('Email', 'Е-пошта'), 'jovan@ironpeak.mk', { icon: 'mail', state: 'focus' })}${select(L('Role', 'Улога'), L('Specialist (massage, physio, nutrition)', 'Специјалист (масажа, физио, исхрана)'))}<div class="col g2"><span class="label">${L('Works at', 'Работи во')}</span><div class="row g4"><span class="row g2">${chk()}<span class="body">${L('Center', 'Центар')}</span></span><span class="row g2">${chk(false)}<span class="body">${L('East', 'Исток')}</span></span></div></div><span class="caption muted">${L('The invitation link is valid for 7 days.', 'Линкот за покана важи 7 дена.')}</span>`, `${btn('ghost', L('Cancel', 'Откажи'))}${btn('primary', L('Send invitation', 'Испрати покана'))}`) });

// ---------- web: settings & admin ----------
const setNav = (on) => `<div class="subnav">${[L('Gym details', 'Податоци'), L('Branding', 'Бренд'), L('Locations & hours', 'Локации и време'), L('Gym rules', 'Правила'), L('Payments', 'Плаќања'), L('Waiver', 'Изјава'), L('Kiosks', 'Киосци'), L('LiftArena plan', 'LiftArena план')].map((t, i) => `<span class="${i === on ? 'sn-on' : ''}">${t}</span>`).join('')}</div>`;
const settings = (g, on, body) => web(g, 10, L('Settings', 'Поставки'), `<div class="settings">${setNav(on)}<div class="col g4">${body}</div></div>`);
const numRow = (t, sub, v, unit) => `<div class="row between srow"><div><div class="body-strong">${t}</div><div class="caption muted">${sub}</div></div><div class="row g2"><span class="field-sm w96">${v}</span><span class="caption muted w80">${unit}</span></div></div>`;
const tglRow = (t, sub, on) => `<div class="row between srow"><div><div class="body-strong">${t}</div><div class="caption muted">${sub}</div></div>${tgl(on)}</div>`;
const fRules = (g) => settings(g, 3, `<div class="rules"><div class="card g1"><span class="heading2">${L('Booking', 'Резервации')}</span>${numRow(L('Booking opens', 'Резервациите се отвораат'), L('How far ahead members can book', 'Колку однапред може да се резервира'), '7', L('days before', 'дена пред'))}${numRow(L('Free cancellation until', 'Бесплатно откажување до'), L('Later cancellations count as late', 'Подоцнежно откажување се смета за доцна'), '6', L('hours before', 'часа пред'))}${numRow(L('Minimum group decision', 'Одлука за минимум учесници'), L('Too few booked → class cancelled, everyone notified', 'Премалку резервации → часот се откажува'), '3', L('hours before', 'часа пред'))}</div>
  <div class="card g1"><span class="heading2">${L('No-shows', 'Непојавувања')}</span>${numRow(L('Block after', 'Блокирај по'), L('No-shows within 30 days', 'Непојавувања во 30 дена'), '3', L('no-shows', 'пати'))}${numRow(L('Block for', 'Блокирај на'), L('Member can\'t book classes', 'Членот не може да резервира'), '7', L('days', 'дена'))}${tglRow(L('Late cancellation counts as a no-show', 'Доцното откажување се смета за непојавување'), '', false)}</div></div>
  <div class="card g1"><span class="heading2">${L('Check-in and payments', 'Пријава и плаќања')}</span>${numRow(L('Counted as in the gym for', 'Се смета дека е во салата'), L('There is no check-out; used for occupancy', 'Нема одјава; се користи за гужвата'), '120', L('minutes', 'минути'))}${tglRow(L('Show occupancy to members', 'Прикажи гужва на членовите'), L('"~42 people now" on the home screen', '„~42 луѓе сега“ на почетниот екран'), true)}${numRow(L('Grace period for failed payments', 'Грејс-период за неуспешни плаќања'), L('Members can still train meanwhile', 'Членовите може да тренираат во меѓувреме'), '5', L('days', 'дена'))}</div>
  <div class="row end-row g3">${btn('secondary', L('Discard', 'Откажи'))}${btn('primary', L('Save changes', 'Зачувај'))}</div>`);
const fPayments = (g) => settings(g, 4, `<div class="card g3"><div class="row between"><div class="row g3"><span class="row-ic">${icon('card', 22)}</span><span class="heading2">Stripe</span>${badge('success', L('Connected', 'Поврзано'))}</div>${btn('secondary', L('Open Stripe dashboard', 'Отвори Stripe'), 'sm')}</div>
  <div class="three">${[[L('Charges', 'Наплата'), true], [L('Payouts', 'Исплати'), true], [L('Details submitted', 'Поднесени податоци'), true]].map(([t, ok]) => `<div class="row g2">${chk(ok)}<span class="body">${t}</span></div>`).join('')}</div><span class="caption muted">${L('Test mode · member payments go to your connected account, no LiftArena fee', 'Тест-режим · плаќањата одат на вашата сметка, без провизија за LiftArena')}</span></div>
  <div class="card g1"><span class="heading2">${L('Manual payments', 'Рачни плаќања')}</span>${tglRow(L('Cash at the front desk', 'Готовина на рецепција'), L('Recorded by front desk, shown in the cash drawer', 'Ги евидентира рецепцијата'), true)}${tglRow(L('Bank transfer', 'Банкарски трансфер'), L('Members see your account number on the offer', 'Членовите ја гледаат вашата сметка'), true)}<div class="srow">${field(L('Bank account (IBAN)', 'Банкарска сметка (IBAN)'), 'MK07 2501 2000 0058 984')}</div></div>`);
const fKiosks = (g) => settings(g, 6, `<div class="card">${tbl([L('Kiosk', 'Киоск'), L('Location', 'Локација'), L('Checks', 'Проверува'), L('Last seen', 'Последно активен'), ''], [[`<div class="row g2">${icon('tablet', 18, 'muted')}<span class="body-strong">${L('Entrance', 'Влез')}</span></div>`, L('Karposh', 'Карпош'), L('Gym access', 'Пристап до салата'), `<span class="row g2"><span class="live-dot"></span>${L('1 min ago', 'пред 1 мин')}</span>`, btn('ghost', L('Revoke', 'Одземи'), 'sm')], [`<div class="row g2">${icon('tablet', 18, 'muted')}<span class="body-strong">${L('Sauna door', 'Врата на сауна')}</span></div>`, L('Karposh', 'Карпош'), L('Sauna', 'Сауна'), L('Yesterday 21:40', 'Вчера 21:40'), btn('ghost', L('Revoke', 'Одземи'), 'sm')]])}</div>
  <div class="card g3"><span class="heading2">${L('Pair a new kiosk', 'Поврзи нов киоск')}</span><span class="body secondary">${L('Open LiftArena on the tablet, choose "Kiosk", and enter this code:', 'Отворете LiftArena на таблетот, изберете „Киоск“ и внесете го кодот:')}</span><div class="pair-code">483 921</div><span class="caption muted">${L('Valid for 10 minutes · Location: Karposh · Checks: Gym access', 'Важи 10 минути · Локација: Карпош · Проверува: Пристап')}</span></div>`);
const meter = (t, v, max, pct) => `<div class="col g2"><div class="row between"><span class="label">${t}</span><span class="caption muted">${v} / ${max}</span></div><div class="bar thin"><span style="width:${pct}%"></span></div></div>`;
const fPlan = (g) => settings(g, 7, `<div class="banner b-info">${icon('clock', 18)}<span class="body grow">${L('Trial ends in 9 days. Choose a plan to keep your gym running.', 'Пробата истекува за 9 дена. Изберете план за да продолжите.')}</span></div>
  <div class="card g3"><span class="heading2">${L('Usage', 'Искористеност')}</span><div class="three">${meter(L('Locations', 'Локации'), 1, 3, 33)}${meter(L('Active members', 'Активни членови'), 312, '1.000', 31)}${meter(L('SMS this month', 'SMS овој месец'), 0, 300, 0)}</div></div>
  <div class="row between"><span class="heading2">${L('Plans', 'Планови')}</span>${seg([L('Monthly', 'Месечно'), L('Yearly · 2 months free', 'Годишно · 2 месеци бесплатно')], 0)}</div>
  <div class="three">${plan('Starter', '1.990', [L('1 location', '1 локација'), L('200 members', '200 членови')])}${plan('Pro', '3.990', [L('3 locations', '3 локации'), L('1,000 members · 300 SMS', '1.000 членови · 300 SMS')], true)}${plan('Business', '7.990', [L('Unlimited', 'Неограничено'), L('1,000 SMS', '1.000 SMS')])}</div>`);
const fAccount = (g) => web(g, -1, L('Account', 'Сметка'), `<div class="two"><div class="card g4"><span class="heading2">${L('My profile', 'Мој профил')}</span><div class="row g4">${avatar('VT', 64)}${btn('secondary', L('Change photo', 'Смени фотографија'), 'sm')}</div><div class="grid2">${field(L('First name', 'Име'), 'Vasil')}${field(L('Last name', 'Презиме'), 'T.')}</div>${field(L('Email', 'Е-пошта'), 'vasil@zenflow.mk', { icon: 'mail', help: L('Confirmed', 'Потврдена') })}${select(L('Language', 'Јазик'), 'Македонски')}</div>
  <div class="card g3"><div class="row between"><span class="heading2">${L('Logged-in devices', 'Најавени уреди')}</span>${btn('secondary', L('Log out everywhere', 'Одјави се насекаде'), 'sm')}</div>${[[L('Chrome on Windows', 'Chrome на Windows'), L('This device', 'Овој уред')], ['iPhone 15', L('Last used 2 h ago', 'Користен пред 2 часа')]].map(([d, s]) => `<div class="row g3">${icon('phone', 20, 'muted')}<div class="grow"><div class="body-strong">${d}</div><div class="caption muted">${s}</div></div></div>`).join('')}</div></div>`);
const fSuspended = (g) => web(g, 0, L('Good morning, Vasil', 'Добро утро, Васил'), `<div class="kpis dim">${['312', '148', money(412300), '6'].map((v, i) => `<div class="card kpi"><div class="caption muted">${[L('Active members', 'Активни членови'), L('Check-ins today', 'Пријави денес'), L('Revenue this month', 'Приход овој месец'), L('Payments overdue', 'Задоцнети плаќања')][i]}</div><div class="display">${v}</div></div>`).join('')}</div><div class="card dim" style="height:300px"></div>`,
  { banner: `<div class="banner b-danger wide">${icon('alert', 20)}<span class="body grow"><span class="body-strong">${L('Your trial has ended. The gym is read-only.', 'Пробата заврши. Теретаната е само за читање.')}</span> ${L('Members can\'t book or check in. All your data is kept.', 'Членовите не може да резервираат или да се пријавуваат. Сите податоци се зачувани.')}</span>${btn('primary', L('Choose a plan', 'Изберете план'), 'sm')}</div>` });
const fAdmin = () => `<div class="screen web brand-lift"><aside class="side"><div class="row g3 side-head"><span class="logo">LA</span><div><div class="heading3">LiftArena</div><div class="caption muted">${L('Platform admin', 'Администратор')}</div></div></div><nav class="side-nav">${[['building', L('Gyms', 'Теретани')], ['chart', L('Stats', 'Статистика')], ['clock', L('Jobs', 'Задачи')]].map(([ic, t], i) => `<div class="nav ${i === 0 ? 'nav-on' : ''}">${icon(ic, 18)}<span class="label">${t}</span></div>`).join('')}</nav></aside>
  <main class="w-main">${topbar(L('Gyms', 'Теретани'))}<div class="w-body"><div class="card">${tbl([L('Gym', 'Теретана'), L('Status', 'Статус'), L('Plan', 'План'), L('Members', 'Членови'), L('Paid until', 'Платено до'), ''], [
    [person('IP', 'Iron Peak', '/g/iron-peak'), badge('success', L('Active', 'Активна')), 'Pro', '312', '31.12.2026', btn('ghost', L('Mark invoice paid', 'Означи фактура платена'), 'sm')],
    [person('ZF', 'Zen Flow', '/g/zen-flow'), badge('info', L('Trial', 'Проба')), '—', '41', L('Trial ends 16 Dec', 'Проба до 16 дек.'), btn('ghost', L('Open', 'Отвори'), 'sm')],
    [person('PF', 'Pulse Fitness', '/g/pulse'), badge('warning', L('PastDue', 'Задоцнета')), 'Starter', '150', '30.11.2026', btn('ghost', L('Mark invoice paid', 'Означи фактура платена'), 'sm')],
    [person('CB', 'CrossBox Bitola', '/g/crossbox-bitola'), badge('danger', L('Suspended', 'Суспендирана')), 'Starter', '88', '31.10.2026', btn('ghost', L('Reactivate', 'Реактивирај'), 'sm')]])}</div></div></main></div>`;
const fPair = () => `<div class="screen kiosk brand-lift"><div class="k-mid col center g6"><span class="logo lg">LA</span><div class="display xl center-t">${L('Pair this tablet', 'Поврзете го таблетот')}</div><div class="body-l secondary center-t">${L('In the dashboard: Settings → Kiosks → Pair a new kiosk. Enter the 6-digit code.', 'Во контролната табла: Поставки → Киосци → Поврзи нов киоск. Внесете го 6-цифрениот код.')}</div>
  <div class="row g3">${'483921'.split('').map((d, i) => `<span class="code-box ${i === 4 ? 'focus' : ''}">${i < 4 ? d : ''}</span>`).join('')}</div>${btn('primary', L('Pair', 'Поврзи'))}</div><div class="k-foot center-t caption muted">${L('This tablet will only check people in. No staff login is stored on it.', 'Таблетот само пријавува членови. На него не се чува најава на персонал.')}</div></div>`;

// ---------- boards ----------
const boards = [
  board('P1 · Mobile · Sign up & join · LiftArena → Zen Flow · Light · English', 'Welcome · Log in · Register (step 2) · Confirm email · New password · Find a gym · Gym preview · Sign waiver. Before a gym is chosen the app uses the neutral LiftArena brand.', GYMS.lift, 'light', 'en', [aWelcome, aLogin, aRegister, aConfirm, aNewPassword, aFind, aPreview, aWaiver]),
  board('P1 · Mobile · Sign up & join · Dark · Македонски', 'Same flow in Macedonian and dark mode', GYMS.lift, 'dark', 'mk', [aWelcome, aLogin, aRegister, aConfirm, aNewPassword, aFind, aPreview, aWaiver]),
  board('P1 · Mobile · Membership & profile · Iron Peak · Dark · Македонски', 'My gyms · My membership · Offers · Payment · You\'re all set · Receipts · Profile & settings (view switch)', GYMS.iron, 'dark', 'mk', [bGyms, bMembership, bOffers, bPay, bDone, bReceipts, bProfile]),
  board('P1 · Mobile · Membership & profile · Zen Flow · Light · English', 'Same screens in English and light mode', GYMS.zen, 'light', 'en', [bGyms, bMembership, bOffers, bPay, bDone, bReceipts, bProfile]),
  board('P1 · Mobile · Special states · Iron Peak · Light · English', 'No membership · Waiver missing · Payment overdue · No valid plan at check-in · Loading · Offline · Error · Gym suspended', GYMS.iron, 'light', 'en', [cNoMembership, cWaiver, cOverdue, cNoPlan, cLoading, cOffline, cError, cSuspended]),
  board('P1 · Web · Public pages & onboarding · Light · English', 'Landing + pricing · Public gym page /g/zen-flow · Log in (error) · Onboarding steps 1, 3, 4, 5, 6, 7 (step 2 Branding is in the key mockups)', GYMS.zen, 'light', 'en', [dLanding, dPublic, dLogin, ob1, ob3, ob4, ob5, ob6, ob7]),
  board('P1 · Web · Dashboard · Iron Peak · Light · English', 'Members list · Member detail · Front desk lookup + sell offer · Catalog: services · Offer builder · Promo codes · Staff + invite', GYMS.iron, 'light', 'en', [eMembers, eMember, eSell, eServices, eOffer, ePromo, eStaff]),
  board('P1 · Web · Dashboard · Iron Peak · Dark · Македонски', 'Same pages in Macedonian and dark mode', GYMS.iron, 'dark', 'mk', [eMembers, eMember, eSell, eServices, eOffer, ePromo, eStaff]),
  board('P1 · Web · Settings, account & admin · Zen Flow · Dark · Македонски', 'Gym rules · Payments · Kiosks · LiftArena plan · Account · Gym suspended (read-only) · Platform admin · Kiosk pairing', GYMS.zen, 'dark', 'mk', [fRules, fPayments, fKiosks, fPlan, fAccount, fSuspended, fAdmin, fPair]),
];

const extraCss = `
.brand-lift{--bp:#4F46E5;--bph:#4338CA;--bonp:#FFFFFF;--bs:#312E81;--bons:#FFFFFF;--ba:#F59E0B;--bona:#111827;--bfont:Inter;--brand-primary-on-white:#4F46E5}
.theme-dark .brand-lift,.brand-lift.theme-dark{--bp:#6366F1;--bs:#3730A3}
.theme-dark .brand-iron{--bp:#DC2626;--bs:#374151}.theme-dark .brand-zen{--bs:#475569}
.theme-light .brand-zen{--bp:#0F766E}.theme-light .brand-iron{--bp:#B91C1C}
.welcome{flex:1;justify-content:center;padding-top:80px}.bottom-stack{position:absolute;left:16px;right:16px;bottom:40px}
.logo.xl{width:88px;height:88px;font-size:32px;border-radius:24px}.logo.inv{background:var(--bonp);color:var(--bp)}
.input.focus{border:2px solid var(--focus);padding:10px 11px}.input.error{border:2px solid var(--d-txt);padding:10px 11px}
.divider{display:flex;align-items:center;gap:12px}.divider::before,.divider::after{content:"";flex:1;height:1px;background:var(--bd)}
.pstep{flex:1;height:4px;border-radius:9px;background:var(--bd)}.pstep.on{background:var(--bp)}
.grid2{display:grid;grid-template-columns:1fr 1fr;gap:12px}.full-w{width:100%}
.big-ic{width:96px;height:96px;border-radius:999px;background:var(--muted-bg);color:var(--t2);display:flex;align-items:center;justify-content:center}
.big-ic.ok{background:var(--s-sub);color:var(--s-txt)}.big-ic.warn{background:var(--w-sub);color:var(--w-txt)}.big-ic.err{background:var(--d-sub);color:var(--d-txt)}
.scan-cta{display:flex;align-items:center;gap:14px;padding:16px;border-radius:14px;background:var(--bp);color:var(--bonp)}
.hero-g{background:var(--bp);color:var(--bonp);padding:8px 16px 24px;display:flex;flex-direction:column;gap:8px}
.waiver{background:var(--surface);border:1px solid var(--bd);border-radius:14px;padding:14px;display:flex;flex-direction:column;gap:8px;height:150px;overflow:hidden}
.sig{border:1.5px dashed var(--bd2);border-radius:14px;padding:12px 16px 10px;display:flex;flex-direction:column;align-items:center;gap:4px;background:var(--surface)}
.sig-line{width:100%;height:1px;background:var(--bd2)}
.tgl{width:44px;height:26px;border-radius:99px;background:var(--bd2);position:relative;flex:none;display:inline-block}.tgl span{position:absolute;top:3px;left:3px;width:20px;height:20px;border-radius:99px;background:#fff;box-shadow:0 1px 2px rgba(0,0,0,.2)}
.tgl.on{background:var(--bp)}.tgl.on span{left:21px}
.row-ic{width:36px;height:36px;border-radius:10px;background:var(--muted-bg);color:var(--t2);display:inline-flex;align-items:center;justify-content:center;flex:none}
.lrow.sel{background:var(--muted-bg)}.trainer-row{padding-top:8px;border-top:1px solid var(--bd);margin-top:4px}
.end{align-items:flex-end}.end-row{justify-content:flex-end}
.st-card{gap:14px}.st-ic{width:40px;height:40px;border-radius:12px;display:inline-flex;align-items:center;justify-content:center;flex:none}
.st-danger-card{border-color:var(--d-txt)}.st-warning-card{border-color:var(--w-txt)}
.noplan{padding:24px;width:100%}.dim{opacity:.45}
.sk{display:block;background:var(--bd)}.b-neutral.banner{background:var(--muted-bg);color:var(--t2)}
.overlay{position:absolute;inset:0;background:rgba(9,9,11,.5);display:flex;align-items:center;justify-content:center}
.dialog{background:var(--raised);border-radius:24px;padding:28px;display:flex;flex-direction:column;gap:16px;box-shadow:0 12px 32px rgba(9,9,11,.24)}
.chip{padding:6px 12px;border-radius:999px;border:1px solid var(--bd2);font-size:13px;font-weight:500;color:var(--t2);white-space:nowrap}.chip-on{background:var(--inverse);color:var(--tinv);border-color:var(--inverse)}
.pager{padding-top:12px}.mono{font-family:'IBM Plex Mono',monospace;font-weight:600}
.utabs{display:flex;gap:24px;border-bottom:1px solid var(--bd)}.utabs span{padding:10px 0;font-size:14px;font-weight:500;color:var(--t2)}.utabs .ut-on{color:var(--t1);font-weight:600;box-shadow:inset 0 -2px 0 var(--focus)}
.change{color:var(--s-txt);font-size:28px;line-height:44px}
.ofb{display:grid;grid-template-columns:1fr 380px;gap:24px;align-items:start}.w160{width:160px}.w96{width:96px}.w80{width:80px}.w400{width:400px}
.settings{display:grid;grid-template-columns:220px 1fr;gap:24px;align-items:start}.subnav{display:flex;flex-direction:column;gap:2px}.subnav span{padding:9px 12px;border-radius:10px;font-size:14px;color:var(--t2)}.subnav .sn-on{background:var(--muted-bg);color:var(--t1);font-weight:600}
.srow{padding:12px 0;border-top:1px solid var(--bd)}
.pair-code{font-size:44px;font-weight:700;letter-spacing:.15em;font-family:'IBM Plex Mono',monospace}
.code-box{width:64px;height:76px;border-radius:14px;border:1px solid var(--bd2);background:var(--surface);display:inline-flex;align-items:center;justify-content:center;font-size:32px;font-weight:700}.code-box.focus{border:2px solid var(--focus)}
.wide{margin:16px 32px 0;border-radius:12px}
.editor{border:1px solid var(--bd2);border-radius:10px;overflow:hidden}.ed-bar{padding:10px 12px;border-bottom:1px solid var(--bd);background:var(--muted-bg);color:var(--t2)}.ed-body{padding:14px;background:var(--surface);min-height:120px}
.hours{padding:6px 0}
.pick.col{align-items:flex-start}.topbar{flex:none}.rules{display:grid;grid-template-columns:1fr 1fr;gap:16px;align-items:start}.rules .srow{padding:10px 0}
.land{flex-direction:column;background:var(--canvas)}.land-nav{padding:20px 64px;border-bottom:1px solid var(--bd);background:var(--surface)}
.land-hero{padding:48px 64px 32px}.land-h{font-size:44px;line-height:52px;font-weight:800;letter-spacing:-.02em;max-width:820px}
.land-plans{padding:0 64px;display:flex;flex-direction:column;gap:16px}.price{gap:10px}
.pub{flex-direction:column}.pub-nav{padding:16px 48px;background:var(--surface);border-bottom:1px solid var(--bd)}
.pub-hero{background:var(--bp);padding:48px;display:flex;flex-direction:column;gap:8px}.inv-t{color:var(--bonp)}.inv-t2{color:var(--bonp);opacity:.85}
.pub-cols{display:grid;grid-template-columns:repeat(4,1fr);gap:16px;padding:24px 48px}.pub-foot{padding:8px}
.split .split-l{width:560px;background:var(--bp);padding:64px;justify-content:center}.split .split-r{flex:1;display:flex;align-items:center;justify-content:center}
`;

export { field, select, tgl, seg, back, chk, settingRow, ms, web, dialog, tbl, person, chip, setNav, settings, numRow, tglRow, extraCss };
if (process.argv[1] && /p1\.mjs$/.test(process.argv[1])) {
  writeFileSync(process.argv[2], page('LiftArena Phase 1 mockups', boards, extraCss));
  console.log('screens', boards.length, 'boards');
}
