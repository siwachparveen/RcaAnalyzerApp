window.rcaDownloadText = (filename, content, mimeType) => {
  const blob = new Blob([content], { type: mimeType || "text/plain;charset=utf-8" });
  const url = URL.createObjectURL(blob);
  const a = document.createElement("a");
  a.href = url;
  a.download = filename;
  document.body.appendChild(a);
  a.click();
  a.remove();
  URL.revokeObjectURL(url);
};

window.rcaCopyText = async (text) => {
  await navigator.clipboard.writeText(text);
};

window.rcaPrintHtml = (html) => {
  const frame = document.createElement("iframe");
  frame.style.position = "fixed";
  frame.style.right = "0";
  frame.style.bottom = "0";
  frame.style.width = "0";
  frame.style.height = "0";
  frame.style.border = "0";
  document.body.appendChild(frame);
  const doc = frame.contentDocument || frame.contentWindow.document;
  doc.open();
  doc.write(html);
  doc.close();
  const cleanup = () => {
    setTimeout(() => frame.remove(), 1000);
  };
  frame.contentWindow.focus();
  frame.contentWindow.onafterprint = cleanup;
  setTimeout(() => {
    frame.contentWindow.print();
  }, 50);
};
