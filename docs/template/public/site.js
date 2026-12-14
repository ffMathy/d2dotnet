// The pages' tree, the breadcrumb, the contents, the neighbours and the search: all from docs/toc.yml (as toc.json) and
// DocFX's index.json. Nothing is loaded from another site.
const meta = name => document.querySelector(`meta[name="${name}"]`)?.content ?? ''
const root = new URL(meta('site:rel') || './', location.href)
const here = location.href.replace(/[?#].*$/, '').replace(/\/$/, '/index.html')
const $ = selector => document.querySelector(selector)

function el(tag, attributes = {}, ...children) {
  const e = document.createElement(tag)
  for (const [k, v] of Object.entries(attributes)) if (v !== undefined && v !== false) e.setAttribute(k, v === true ? '' : v)
  e.append(...children.filter(c => c !== undefined && c !== null))
  return e
}

const svg = (box, body, name) => {
  const t = document.createElement('template')
  t.innerHTML = `<svg class="${name}" aria-hidden="true" viewBox="0 0 ${box} ${box}">${body}</svg>`
  return t.content.firstChild
}
const ring = () => svg(16, '<path class="left" d="M6 1.4a7 7 0 0 0 0 13.2"/><path class="right" d="M10 1.4a7 7 0 0 1 0 13.2"/><circle cx="8" cy="8" r="2.4"/>', 'ring')

async function readToc(url) {
  const { items } = await (await fetch(url)).json()
  const resolve = item => {
    if (item.href) item.url = new URL(item.href, url).href
    item.items?.forEach(resolve)
    return item
  }
  return items.map(resolve)
}

const groups = (await readToc(new URL('toc.json', root))).filter(g => g.items)
const pages = groups.flatMap(g => flat(g.items).map(p => ({ ...p, group: g })))
const page = pages.find(p => p.url === here)
const isApi = here.startsWith(new URL('api/', root).href)
const layout = document.body.dataset.layout

function flat(items) { return items.flatMap(i => [...(i.url ? [i] : []), ...flat(i.items ?? [])]) }

// ---- The header ----

const part = isApi ? 'API' : layout === 'all' ? 'All pages' : page?.group.part
$(`.main [data-part="${part}"]`)?.setAttribute('aria-current', 'true')

$('button.theme').onclick = () => {
  const theme = document.documentElement.getAttribute('data-bs-theme') === 'dark' ? 'light' : 'dark'
  localStorage.setItem('theme', theme)
  // (A diagram is drawn in its theme's colours once.)
  if ($('.mermaid')) location.reload()
  else document.documentElement.setAttribute('data-bs-theme', theme)
}

const menu = $('button.menu')
menu.onclick = () => {
  const open = document.body.classList.toggle('menu-open')
  menu.setAttribute('aria-expanded', open)
  menu.setAttribute('aria-label', open ? 'Close the menu' : 'Open the menu')
}

// ---- The tree: where you are in it is the marker on the route ----

const tree = $('#pages')
if (isApi) await apiTree()
else pagesTree()
tree.querySelector('[aria-current]')?.scrollIntoView({ block: 'center' })
scrollTo(0, location.hash ? scrollY : 0)

function pagesTree() {
  for (const group of groups) {
    const box = el('details', { open: group === page?.group }, el('summary', {}, group.name))
    const route = el('div', { class: 'route' })
    for (const item of group.items) {
      route.append(entry(item))
      // (A page with pages of its own, as the migration log: they show while one of them is open.)
      if (item.items && flat([item]).some(p => p.url === here)) route.append(...item.items.map(i => entry(i, true)))
    }
    box.append(route)
    tree.append(box)
  }
  tree.append(
    el('a', { class: 'everything', href: new URL('api/D2Dotnet.Automation.html', root).href }, 'API reference'),
    el('a', { class: 'everything', href: new URL('all-pages.html', root).href }, 'All pages'))
}

function entry(item, inner) {
  const on = item.url === here
  return el('a', { href: item.url, class: inner ? 'inner' : undefined, 'aria-current': on && 'page' }, on ? ring() : el('span', { class: 'stop' }), item.name)
}

async function apiTree() {
  const spaces = new Map()
  const walk = (items, space) => {
    for (const i of items) {
      const isSpace = i.type === 'Namespace' || (!i.type && i.items)
      if (isSpace) {
        if (i.url) spaces.set(i.url, { name: i.name, url: i.url, types: [] })
        walk(i.items ?? [], i.url ?? space)
      } else if (i.url) spaces.get(space)?.types.push(i)
    }
  }
  const toc = await readToc(new URL('api/toc.json', root))
  const full = (items, prefix) => items.forEach(i => { if (i.items) { const n = i.name.startsWith(prefix) ? i.name : prefix + i.name; full(i.items, n + '.'); i.name = n } })
  full(toc, '')
  walk(toc)
  const filter = el('input', { type: 'search', placeholder: 'attack', autocomplete: 'off', spellcheck: 'false' })
  tree.append(el('label', { class: 'filter' }, 'Filter types', filter))
  const boxes = [...spaces.values()].map(s => {
    const types = s.types.map(t => { const a = entry(t); a.dataset.name = t.name.toLowerCase(); return a })
    const current = here === s.url || s.types.some(t => t.url === here)
    const title = el('a', { class: 'stopless', href: s.url, 'aria-current': here === s.url && 'page' }, here === s.url ? ring() : el('span', { class: 'stop' }), 'Overview')
    const box = el('details', { open: current }, el('summary', {}, s.name.replace(/^D2Dotnet\.Automation\./, '').replace(/^D2Dotnet\./, '')), el('div', { class: 'route code' }, title, ...types))
    tree.append(box)
    return { box, title, types, current }
  })
  filter.oninput = () => {
    const wanted = filter.value.trim().toLowerCase()
    for (const { box, title, types, current } of boxes) {
      let some = false
      for (const t of types) { t.hidden = !!wanted && !t.dataset.name.includes(wanted); some ||= !t.hidden }
      title.hidden = !!wanted
      box.hidden = !!wanted && !some
      box.open = wanted ? some : current
    }
  }
}

// ---- Round the article ----

const article = $('article')
const heading = article.querySelector('h1')

if (page || isApi) {
  const space = isApi ? tree.querySelector('[aria-current]')?.closest('details')?.querySelector('summary')?.textContent : undefined
  $('#crumbs').append(
    el('a', { href: new URL('index.html', root).href }, 'Docs'), ' / ',
    isApi ? el('a', { href: new URL('api/D2Dotnet.Automation.html', root).href }, 'API') : el('a', { href: page.group.items[0].url }, page.group.name), ' / ',
    isApi ? space ?? '' : page.name)
}

const headings = [...article.querySelectorAll(isApi ? 'h2, h3[id], h3.section' : 'h2')].filter(h => h.id)
const shown = isApi ? headings.filter(h => h.tagName === 'H3' || headings.length < 12) : headings
if (shown.length > 1 && !layout) {
  const links = () => shown.map(h => el('a', { href: `#${h.id}` }, (h.querySelector('a') && isApi ? h.textContent.replace(/\(.*$/s, '') : h.textContent).trim()))
  $('#contents').append(el('div', {}, 'On this page'), ...links())
  $('#contents-phone').append(...links())
  $('#contents-phone').hidden = false
  $('#contents-phone').onclick = e => { if (e.target.closest('a')) $('#contents-phone').open = false }
  const of = new Map(shown.map((h, i) => [h, $('#contents').querySelectorAll('a')[i]]))
  const mark = () => {
    let at = shown[0]
    for (const h of shown) if (h.getBoundingClientRect().top < 160) at = h
    if (innerHeight + scrollY > document.documentElement.scrollHeight - 4) at = shown.findLast(h => h.getBoundingClientRect().top < innerHeight) ?? at
    for (const [h, a] of of) a.classList.toggle('on', h === at)
  }
  addEventListener('scroll', mark, { passive: true })
  mark()
}

const list = text => text?.split(',').map(t => t.trim()).filter(Boolean) ?? []
const related = []
if (page) {
  for (const file of list(page.related)) {
    const to = pages.find(p => p.url === new URL(file.replace(/\.md$/, '.html'), root).href)
    if (to) related.push([to.name, to.url])
    else console.warn(`Related page not found: ${file}`)
  }
}
if (isApi && heading) {
  const type = heading.textContent.trim().split(/\s+/).pop()
  for (const p of pages) if (list(p.types).includes(type)) related.push([p.name, p.url])
}
if (related.length && isApi) {
  // (A role's page names its guide at the top, where its namespace is.)
  const links = related.flatMap(([name, url], i) => [i ? ', ' : '', el('a', { href: url }, name)])
  const facts = el('dl', {}, el('dt', {}, related.length > 1 ? 'Guides' : 'Guide'), el('dd', {}, ...links))
  article.querySelector('.facts')?.append(facts)
} else if (related.length) {
  $('#related').append(el('div', {}, ...related.map(([name, url]) => el('a', { href: url }, name))))
  $('#related').hidden = false
}

if (page) {
  const at = pages.indexOf(page)
  const link = (p, text, side) => p && el('a', { href: p.url, class: side }, el('span', {}, text), p.name)
  $('#next').append(...[link(pages[at - 1], 'Previous', 'back'), link(pages[at + 1], 'Next', 'on')].filter(Boolean))
  $('#next').hidden = false
}

// The groups with every page and its line: on the home page and the page of all pages.
for (const into of document.querySelectorAll('.all-groups')) {
  for (const group of groups) {
    // (The home page shows the beginning of a long one.)
    const some = layout === 'home' && group.items.length > 8 ? group.items.slice(0, 6) : layout === 'all' ? flat(group.items) : group.items
    into.append(el('section', {},
      el('h2', {}, group.name), el('p', {}, group.description ?? ''),
      ...some.map(p => el('a', { href: p.url }, el('b', {}, p.name), el('span', {}, p.description ?? ''))),
      some.length < group.items.length ? el('a', { href: new URL('all-pages.html', root).href }, el('b', {}, `${group.items.length - some.length} more`), el('span', {}, 'On the page of all pages.')) : null))
  }
}

for (const box of document.querySelectorAll('.tasks li')) box.append(ring())
for (const link of document.querySelectorAll('.tasks li a, .guides li a')) link.closest('li').onclick = e => { if (e.target !== link) link.click() }

if (matchMedia('(prefers-reduced-motion: reduce)').matches) for (const v of document.querySelectorAll('video')) { v.autoplay = false; v.pause() }

// ---- The search ----

const dialog = $('#search'), query = $('#query'), found = $('#found')
const common = new Set('a an and are as at be by can could do does for from get her how i if in into is it its let make me my of on or she should so that the their them then there they this to use want we what when where which who why will with you your'.split(' '))
let documents, at = 0

// One word as it is looked for: without its ending, so that "classes" finds "class" and "drawing" finds "draw".
const stem = w => w.length > 4 ? w.replace(/(sses)$/, 'ss').replace(/(?<=[^s])s$/, '').replace(/ing$/, '') : w
const escape = w => w.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

async function load() {
  documents ??= (async () => {
    const index = Object.values(await (await fetch(new URL('index.json', root))).json())
    return index.filter(d => !/(^|\/)(toc|all-pages|index)\.html$/.test(d.href) || d.href === 'how-to/index.html').map(d => {
      const url = new URL(d.href, root).href
      const p = pages.find(x => x.url === url)
      const api = d.href.startsWith('api/')
      const title = p?.name ?? d.title.replace(/ \| D2Dotnet$/, '').replace(/^(Class|Interface|Struct|Enum|Delegate|Namespace) /, '')
      const text = (d.summary ?? d.keywords ?? '').replace(/\s+/g, ' ')
      return {
        url, title, text, api,
        where: p ? p.group.name : api ? `API, ${d.href.slice(4).replace(/\.html$/, '').replace(/\.[^.]+$/, '')}` : '',
        line: p?.description,
        // (A type's name is found by its parts too: "attack" finds IAttackStrategy.)
        name: `${title} ${title.replace(/([a-z])([A-Z])/g, '$1 $2').replace(/^I([A-Z][a-z])/, '$1')}`.toLowerCase(),
        about: `${p?.description ?? ''} ${p?.keywords ?? ''} ${p?.types ?? ''}`.toLowerCase(),
        body: text.toLowerCase(),
        weight: p ? (/architecture\/log/.test(url) ? .35 : /architecture/.test(url) ? .7 : 1) : api ? .5 : .6
      }
    })
  })()
  return documents
}

function score(d, words, whole) {
  let sum = 0, hit = 0
  for (const { start, rare } of words) {
    const inName = start.test(d.name), inAbout = start.test(d.about)
    const times = d.body.match(start.all)?.length ?? 0
    if (inName || inAbout || times) hit++
    sum += rare * ((inName ? 12 : 0) + (inAbout ? 7 : 0) + Math.log2(1 + times))
  }
  if (!hit) return 0
  const exact = d.title.toLowerCase() === whole || d.title.toLowerCase() === `i${whole}`
  return (sum * (hit / words.length) ** 2) * d.weight + (exact ? 100 : 0)
}

async function look() {
  const whole = query.value.trim().toLowerCase()
  const all = await load()
  if (whole !== query.value.trim().toLowerCase()) return
  let words = whole.split(/[^\p{L}\p{N}]+/u).filter(Boolean)
  const telling = words.filter(w => !common.has(w))
  words = (telling.length ? telling : words).map(w => {
    const word = escape(stem(w)), start = new RegExp(`(?<![\\p{L}\\p{N}])${word}`, 'u')
    start.all = new RegExp(start.source, 'gu')
    return { word, start, rare: 1 + Math.log(all.length / (1 + all.filter(d => start.test(d.body) || start.test(d.name)).length)) / 4 }
  })
  const best = !words.length ? pages.slice(0, 8).map(p => ({ d: { url: p.url, title: p.name, where: p.group.name, line: p.description } }))
    : all.map(d => ({ d, s: score(d, words, whole) })).filter(x => x.s > 0).sort((a, b) => b.s - a.s).slice(0, 12)
  at = 0
  found.replaceChildren(...best.map(({ d }, i) => {
    const row = el('a', { href: d.url, role: 'option', id: `found-${i}`, 'aria-selected': 'false' }, el('i', {}, ring()),
      el('span', {}, el('b', {}, d.title), el('em', {}, d.where), el('span', {}, ...excerpt(d, words))))
    row.onmousemove = () => { if (at !== i) { at = i; select(false) } }
    return row
  }))
  if (!best.length) found.append(el('p', {}, 'Nothing found. ', el('a', { href: new URL('all-pages.html', root).href }, 'Look through all pages')))
  select(false)
}

function excerpt(d, words) {
  if (d.line) return [d.line]
  const first = words.map(w => d.body.search(w.start)).filter(i => i >= 0)
  let from = Math.max(0, Math.min(...first, d.text.length) - 50)
  if (from) from = d.text.indexOf(' ', from) + 1
  const text = d.text.slice(from, from + 170)
  const marks = words.length ? text.split(new RegExp(`((?<![\\p{L}\\p{N}])(?:${words.map(w => w.word).join('|')})[\\p{L}\\p{N}]*)`, 'iu')) : [text]
  return [from ? '… ' : '', ...marks.map((t, i) => i % 2 ? el('mark', {}, t) : t), from + 170 < d.text.length ? ' …' : '']
}

function select(scroll = true) {
  const rows = [...found.querySelectorAll('a[role=option]')]
  rows.forEach((r, i) => r.setAttribute('aria-selected', i === at))
  if (scroll) rows[at]?.scrollIntoView({ block: 'nearest' })
  query.setAttribute('aria-activedescendant', rows.length ? `found-${at}` : '')
}

function openSearch() {
  if (dialog.open) return
  dialog.showModal()
  query.select()
  look()
}

$('button.find').onclick = openSearch
$('button.find').onpointerenter = load
query.oninput = look
addEventListener('keydown', e => {
  const typing = e.target.closest?.('input, textarea, select, [contenteditable]')
  if ((e.key === '/' && !typing && !e.ctrlKey && !e.metaKey && !e.altKey) || (e.key.toLowerCase() === 'k' && (e.ctrlKey || e.metaKey))) {
    e.preventDefault()
    openSearch()
  }
})
query.onkeydown = e => {
  const rows = found.querySelectorAll('a[role=option]')
  if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    e.preventDefault()
    at = (at + (e.key === 'ArrowDown' ? 1 : -1) + rows.length) % (rows.length || 1)
    select()
  } else if (e.key === 'Enter') {
    e.preventDefault()
    rows[at]?.click()
  }
}
found.onclick = e => { if (e.target.closest('a')) dialog.close() }
dialog.onclick = e => { if (e.target === dialog) dialog.close() }
document.documentElement.dataset.ready = ''
