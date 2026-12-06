(() => {
  const check = (ok, message) => { if (!ok) throw Error(message); };
  const snapshot = window.officeSnapshot;
  const data = snapshot.dashboard;
  check(data?.tasks?.length && data?.tokens?.length, "Missing task or token records in office snapshot");
  const must = snapshot.requirements.filter(r => /^must$/i.test(r.priority));
  const completed = data.tasks.filter(t => t.status === "complete").length;
  const expected = new Map([
    ["Project confidence", snapshot.confidence],
    ["Must-haves at gate", 100 * must.filter(r => r.score >= data.gate && /^none$/i.test(r.blocker)).length / must.length],
    ["Required scope proven", 100 * must.filter(r => r.proven).length / must.length],
    ["Assignments complete", 100 * completed / data.tasks.length]
  ]);
  for (const [name, pct] of expected) {
    const card = [...document.querySelectorAll("#metrics article")].find(c => c.querySelector("h2").textContent === name);
    const ring = card?.querySelector(".metric-ring");
    check(ring?.textContent === Math.round(pct) + "%" && ring.getBoundingClientRect().width > 0, name + " ring");
    check(Math.abs(parseFloat(getComputedStyle(ring).getPropertyValue("--percent")) - pct) < 0.001, name + " chart value");
  }
  const rows = [...document.querySelectorAll("#workload-table tbody tr")];
  for (const owner of new Set(data.tasks.map(t => t.owner))) {
    const cells = rows.find(row => row.cells[0].textContent === owner)?.cells;
    const assigned = data.tasks.filter(t => t.owner === owner);
    const done = assigned.filter(t => t.status === "complete").length;
    check(cells?.[2].textContent === done + " / " + assigned.length, owner + " assignments");
    const bar = cells[2].querySelector(".assignment-bar");
    check(bar?.getBoundingClientRect().width > 0, owner + " bar");
    check(Math.abs(parseFloat(getComputedStyle(bar).getPropertyValue("--complete")) - 100 * done / assigned.length) < 0.001, owner + " completion");
  }
  const measured = data.tokens.filter(t => t.total != null);
  const total = measured.reduce((sum, item) => sum + BigInt(item.total), 0n);
  const label = measured.length ? total.toLocaleString() : "Unknown";
  check(document.querySelector("#token-total").textContent.endsWith("· " + label), "Recorded token total");
  window.initialManagementCard = document.querySelector("#metrics article");
  return snapshot.updated + " | " + snapshot.confidence + "% confidence | " + completed + "/" + data.tasks.length +
    " complete | " + rows.length + " workload rows | " + label + " recorded tokens";
})()
