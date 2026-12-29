// All user-supplied content is already rendered as text. Keep navigation local.
const byId = id => document.getElementById(id)
const download = byId('download')
download.hidden = false
download.addEventListener('click', () => {
  const file = new Blob([byId('report-data').textContent], { type: 'application/json' })
  const link = document.createElement('a')
  link.href = URL.createObjectURL(file)
  link.download = 'architecture.json'
  link.click()
  setTimeout(() => URL.revokeObjectURL(link.href), 1000)
})

const filters = byId('filters')
if (filters) {
  const rows = Array.from(document.querySelectorAll('article'))
  const query = byId('query'), severity = byId('severity'), rule = byId('rule')
  const entries = rows.map(row => ({
    row, rule: row.querySelector('strong').textContent, text: row.textContent.toLowerCase()
  }))
  function filter() {
    // Match each part of a label such as "FC012 (dot) clock-read". Keep the words of a phrase together.
    const terms = query.value.toLowerCase().split('\u00b7').map(part => part.trim()).filter(Boolean)
    let count = 0
    for (const item of entries) {
      item.row.hidden = (rule.value && rule.value !== item.rule) ||
        (severity.value && severity.value !== item.row.className) || !terms.every(term => item.text.includes(term))
      if (!item.row.hidden) count++
    }
    byId('matches').textContent = count + ' of ' + entries.length + ' entries'
  }
  function reset() {
    query.value = severity.value = rule.value = ''
    filter()
  }
  filters.hidden = false
  filters.addEventListener('input', filter)
  byId('clear').addEventListener('click', reset)
  window.addEventListener('hashchange', () => {
    const target = document.querySelector('article:target')
    if (target?.hidden) {
      reset()
      target.scrollIntoView()
    }
  })
  filter()
  // Going back restores the typed query after this script has run.
  window.addEventListener('pageshow', filter)
}
