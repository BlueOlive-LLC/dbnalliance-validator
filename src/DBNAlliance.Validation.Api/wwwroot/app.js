// Upload page for the DBNAlliance validator. Plain JavaScript, no external resources.
(() => {
  "use strict";

  const $ = (id) => document.getElementById(id);
  const form = $("form"), fileInput = $("file"), drop = $("drop"), dropText = $("drop-text");
  const xmlInput = $("xml"), profileSelect = $("profile"), submit = $("submit");
  const result = $("result"), errorBox = $("error");
  let lastReport = null;

  // Text only: every value from a report is inserted with textContent, never as HTML.
  const el = (tag, attrs = {}, text) => {
    const node = document.createElement(tag);
    Object.entries(attrs).forEach(([k, v]) => node.setAttribute(k, v));
    if (text !== undefined && text !== null) node.textContent = String(text);
    return node;
  };

  fetch("/api/v1/profiles")
    .then((r) => r.ok ? r.json() : [])
    .then((profiles) => profiles.forEach((p) => profileSelect.append(el("option", { value: p.id }, p.name))))
    .catch(() => { /* detection still works without the list */ });


  const setFile = (file) => { dropText.textContent = file ? `${file.name} (${Math.ceil(file.size / 1024)} KB)` : "Drop an XML file here, or click to choose one"; };
  // One input at a time: choosing a file clears pasted XML, and typing XML clears the file.
  fileInput.addEventListener("change", () => { setFile(fileInput.files[0]); if (fileInput.files.length) xmlInput.value = ""; });
  xmlInput.addEventListener("input", () => { if (xmlInput.value && fileInput.files.length) { fileInput.value = ""; setFile(null); } });
  ["dragenter", "dragover"].forEach((e) => drop.addEventListener(e, (ev) => { ev.preventDefault(); drop.classList.add("over"); }));
  ["dragleave", "drop"].forEach((e) => drop.addEventListener(e, (ev) => { ev.preventDefault(); drop.classList.remove("over"); }));
  drop.addEventListener("drop", (ev) => {
    if (ev.dataTransfer.files.length) { fileInput.files = ev.dataTransfer.files; setFile(fileInput.files[0]); xmlInput.value = ""; }
  });

  form.addEventListener("submit", async (ev) => {
    ev.preventDefault();
    errorBox.hidden = true;
    const file = fileInput.files[0];
    const pasted = xmlInput.value.trim();
    if (!file && !pasted) { showError("Choose a file or paste XML first."); return; }

    const query = profileSelect.value ? `?profile=${encodeURIComponent(profileSelect.value)}` : "";
    const init = { method: "POST", headers: { Accept: "application/json" } };
    if (file) { init.body = new FormData(); init.body.append("file", file); }
    else { init.body = pasted; init.headers["Content-Type"] = "application/xml"; }

    submit.disabled = true;
    try {
      const response = await fetch(`/api/v1/validate${query}`, init);
      const body = await response.json().catch(() => null);
      if (!response.ok) { showError(body?.detail || body?.title || `Request failed (${response.status}).`); return; }
      lastReport = body;
      render(body);
    } catch {
      showError("Could not reach the validator.");
    } finally {
      submit.disabled = false;
    }
  });

  $("download").addEventListener("click", (ev) => {
    ev.preventDefault();
    if (!lastReport) return;
    const blob = new Blob([JSON.stringify(lastReport, null, 2)], { type: "application/json" });
    const link = el("a", { href: URL.createObjectURL(blob), download: "dbnalliance-validation-report.json" });
    link.click();
    URL.revokeObjectURL(link.href);
  });

  function showError(message) {
    result.hidden = true;
    errorBox.textContent = message;
    errorBox.hidden = false;
  }

  function render(report) {
    result.hidden = false;
    const verdict = $("verdict");
    verdict.className = `verdict ${report.valid ? "valid" : "invalid"}`;
    verdict.textContent = report.valid ? "Valid" : "Invalid";
    // Totals include the payloads inside an XHE envelope, which carry their own summary.
    const total = (r) => (r.payloads || []).map(total).reduce(
      (a, b) => ({ errors: a.errors + b.errors, warnings: a.warnings + b.warnings }),
      { errors: r.summary.fatal + r.summary.errors, warnings: r.summary.warnings });
    const s = total(report);
    const note = report.valid && !report.complete ? " Some checks were skipped; see below." : "";
    verdict.append(el("small", {}, `${s.errors} error(s), ${s.warnings} warning(s) · ${report.durationMs} ms.${note}`));

    const facts = $("facts");
    facts.replaceChildren();
    const d = report.document;
    [["Document type", d.profileName], ["Detected by", d.detectedBy], ["Root element", d.rootElement], ["CustomizationID", d.customizationId]]
      .filter(([, v]) => v)
      .forEach(([k, v]) => facts.append(el("dt", {}, k), el("dd", {}, v)));

    $("checks").replaceChildren(...report.checks.map(checkItem));
    fillFindings($("findings").tBodies[0], report.findings);
    $("findings-title").hidden = $("findings").hidden = report.findings.length === 0;

    const payloads = $("payloads");
    payloads.replaceChildren();
    (report.payloads || []).forEach((p, i) => {
      const box = el("div", { class: "payload" });
      box.append(el("h2", {}, `Payload ${i + 1}: ${p.document.profileName || "unknown"} — ${p.valid ? "valid" : "invalid"}`));
      box.append(el("ul", { class: "checks" }));
      box.lastChild.replaceChildren(...p.checks.map(checkItem));
      if (p.findings.length) {
        const table = el("table");
        table.append(el("thead"), el("tbody"));
        table.tHead.append(el("tr"));
        ["Severity", "Message", "Where", "Rule"].forEach((h) => table.tHead.rows[0].append(el("th", {}, h)));
        fillFindings(table.tBodies[0], p.findings);
        box.append(table);
      }
      payloads.append(box);
    });
  }

  function checkItem(c) {
    const label = { xml: "XML", detection: "Document type", schema: "Schema (XSD)", businessRules: "DBNAlliance business rules" }[c.stage] || c.stage;
    const li = el("li", { class: c.status }, label);
    const extra = [c.status, c.detail, c.rulesEvaluated ? `${c.rulesEvaluated} assertions evaluated` : null].filter(Boolean).join(" · ");
    li.append(el("span", {}, ` — ${extra}`));
    return li;
  }

  function fillFindings(tbody, findings) {
    tbody.replaceChildren(...findings.map((f) => {
      const tr = el("tr");
      tr.append(el("td", { class: `sev ${f.severity}` }, f.severity));
      tr.append(el("td", {}, f.message));
      const where = el("td");
      if (f.line) where.append(el("div", {}, `Line ${f.line}${f.column ? `, col ${f.column}` : ""}`));
      if (f.location) where.append(el("code", {}, f.location));
      tr.append(where);
      tr.append(el("td", { class: "rule" }, f.ruleId || ""));
      return tr;
    }));
  }
})();
