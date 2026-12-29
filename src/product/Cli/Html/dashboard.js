const byId = id => document.getElementById(id)
if (byId('query')) {
  const cards = [...document.querySelectorAll('.card')]
  const rows = [...document.querySelectorAll('details')].map(row => ({ row, text: row.textContent.toLowerCase() }))
  const query = byId('query')
  let status = ''
  function filter() {
    const term = query.value.trim().toLowerCase()
    let count = 0
    for (const { row, text } of rows) {
      row.hidden = Boolean(status && row.dataset.status !== status) || !text.includes(term)
      if (!row.hidden) count++
    }
    for (const card of cards) card.setAttribute('aria-pressed', String(card.dataset.status === status))
    byId('matches').textContent = count + ' of ' + rows.length + ' repositories'
    byId('empty').hidden = count > 0
  }

  for (const card of cards) {
    card.disabled = false
    card.addEventListener('click', () => {
      status = status === card.dataset.status ? '' : card.dataset.status
      filter()
    })
  }
  byId('filters').hidden = false
  query.addEventListener('input', filter)
  byId('clear').addEventListener('click', () => {
    query.value = status = ''
    filter()
    query.focus()
  })
  window.addEventListener('pageshow', filter)
  filter()
}

byId('download').hidden = false
byId('download').addEventListener('click', () => {
  const data = new Blob([byId('report-data').textContent], { type: 'application/json' })
  const link = document.createElement('a')
  link.href = URL.createObjectURL(data)
  link.download = byId('query') ? 'team-dashboard.json' : 'analyzer-accuracy.json'
  link.click()
  setTimeout(() => URL.revokeObjectURL(link.href), 1000)
})
