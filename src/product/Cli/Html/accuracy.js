
const bench = document.getElementById('accuracy')
const groups = [...bench.querySelectorAll('.bench')]
const fixture = byId('fixture')
const profile = byId('profile')
const version = byId('analyzer')
function compareRuns() {
  let count = 0
  for (const group of groups) {
    const runs = [...group.querySelectorAll('tbody tr')]
    for (const row of runs) {
      row.hidden = version.value !== '' && row.dataset.version !== '-1' && row.dataset.version !== version.value
    }
    group.hidden = (version.value !== '' && !runs.some(r => r.dataset.version === version.value)) ||
      (fixture.value !== '' && fixture.value !== group.dataset.fixture) ||
      (profile.value !== '' && profile.value !== group.dataset.policy)
    if (!group.hidden) count += runs.filter(r => !r.hidden).length
  }
  byId('bench-count').textContent = count + (count === 1 ? ' run' : ' runs')
  bench.querySelector('.bench-empty').hidden = count !== 0
}
bench.querySelector('.bench-controls').hidden = false
fixture.addEventListener('change', compareRuns)
profile.addEventListener('change', compareRuns)
version.addEventListener('change', compareRuns)
byId('bench-reset').addEventListener('click', () => {
  fixture.value = profile.value = version.value = ''
  compareRuns()
  fixture.focus()
})
window.addEventListener('pageshow', compareRuns)
compareRuns()
