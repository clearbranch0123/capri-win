"""
CAPRI-WIN // Lightweight Document Text Extractor (.pdf, .docx, .xlsx).

Zero-Qt, pure-Python extractors with strict zip-bomb / size caps:
- `.docx`: stdlib `zipfile` + `xml.etree.ElementTree` (paragraphs + tables)
- `.xlsx`: stdlib `zipfile` + `xml.etree.ElementTree` (shared strings + sheet rows)
- `.pdf`: uses pure-Python `pypdf` if installed, with a lightweight stdlib fallback for simple streams
"""

from __future__ import annotations

import re
import xml.etree.ElementTree as ET
import xml.parsers.expat as expat
import zipfile
import zlib
from pathlib import Path

MAX_ARCHIVE_MEMBER_BYTES = 16 * 1024 * 1024
MAX_PDF_FILE_BYTES = 32 * 1024 * 1024
MAX_PDF_STREAM_BYTES = 4 * 1024 * 1024
MAX_DOC_CHARS = 24000
MAX_XLSX_SHEETS = 10
MAX_XLSX_ROWS_PER_SHEET = 200
MAX_PDF_PAGES = 60

SUPPORTED_DOCUMENT_EXTENSIONS = frozenset({".pdf", ".docx", ".xlsx"})


def _safe_zip_read(zf: zipfile.ZipFile, member_name: str) -> bytes:
    info = zf.getinfo(member_name)
    if info.file_size > MAX_ARCHIVE_MEMBER_BYTES:
        raise ValueError(f"XML member '{member_name}' exceeds {MAX_ARCHIVE_MEMBER_BYTES // (1024 * 1024)} MB safety limit")
    chunks: list[bytes] = []
    total = 0
    with zf.open(info, "r") as stream:
        while True:
            buf = stream.read(65536)
            if not buf:
                break
            total += len(buf)
            if total > MAX_ARCHIVE_MEMBER_BYTES:
                raise ValueError(f"Decompressed '{member_name}' exceeds safety limit")
            chunks.append(buf)
    return b"".join(chunks)


def _parse_xml_safe(xml_bytes: bytes, *, source_name: str = "xml") -> ET.Element:
    """
    Validate XML with native C Expat before building the ElementTree, unconditionally
    forbidding DTD and entity declarations across UTF-8/UTF-16/UTF-32 and any preamble length.
    """
    exp = expat.ParserCreate()
    exp.SetParamEntityParsing(expat.XML_PARAM_ENTITY_PARSING_NEVER)

    def _forbid_dtd(*_args: object) -> None:
        raise ValueError(f"Rejected unsafe XML DTD/entity declaration in '{source_name}'")

    exp.StartDoctypeDeclHandler = _forbid_dtd
    exp.EntityDeclHandler = _forbid_dtd
    exp.UnparsedEntityDeclHandler = _forbid_dtd
    exp.ExternalEntityRefHandler = lambda *_a: 0
    exp.Parse(xml_bytes, True)
    return ET.fromstring(xml_bytes)


def _clip(text: str, max_chars: int) -> str:
    limit = max(256, min(MAX_DOC_CHARS, int(max_chars)))
    if len(text) > limit:
        return text[:limit] + f"\n... [документ обрезан по лимиту {limit} символов]"
    return text


def extract_docx_text(path: Path, *, max_chars: int = 16000) -> str:
    with zipfile.ZipFile(path, "r") as zf:
        if "word/document.xml" not in zf.namelist():
            raise ValueError("Файл не является корректным .docx (отсутствует word/document.xml)")
        xml_bytes = _safe_zip_read(zf, "word/document.xml")

    root = _parse_xml_safe(xml_bytes, source_name="word/document.xml")
    ns = {"w": "http://schemas.openxmlformats.org/wordprocessingml/2006/main"}
    blocks: list[str] = []

    body = root.find("w:body", ns)
    target = body if body is not None else root
    for child in target:
        tag = child.tag.rsplit("}", 1)[-1]
        if tag == "p":
            texts = [t.text for t in child.findall(".//w:t", ns) if t.text]
            line = "".join(texts).strip()
            if line:
                blocks.append(line)
        elif tag == "tbl":
            for tr in child.findall(".//w:tr", ns):
                cells: list[str] = []
                for tc in tr.findall("./w:tc", ns):
                    ct = "".join(t.text for t in tc.findall(".//w:t", ns) if t.text).strip()
                    cells.append(ct)
                if any(cells):
                    blocks.append(" | ".join(cells))
    return _clip("\n".join(blocks), max_chars)


def extract_xlsx_text(path: Path, *, max_chars: int = 16000) -> str:
    with zipfile.ZipFile(path, "r") as zf:
        names = zf.namelist()
        shared_strings: list[str] = []
        if "xl/sharedStrings.xml" in names:
            ss_root = _parse_xml_safe(_safe_zip_read(zf, "xl/sharedStrings.xml"), source_name="xl/sharedStrings.xml")
            for si in ss_root:
                if si.tag.rsplit("}", 1)[-1] == "si":
                    parts = [el.text for el in si.iter() if el.tag.rsplit("}", 1)[-1] == "t" and el.text]
                    shared_strings.append("".join(parts))

        sheet_files = sorted(
            n for n in names if re.fullmatch(r"xl/worksheets/sheet\d+\.xml", n)
        )[:MAX_XLSX_SHEETS]
        if not sheet_files:
            raise ValueError("Файл не является корректным .xlsx (не найдены листы xl/worksheets/sheet*.xml)")

        out_lines: list[str] = []
        for idx, sf in enumerate(sheet_files, 1):
            sh_root = _parse_xml_safe(_safe_zip_read(zf, sf), source_name=sf)
            out_lines.append(f"=== Sheet {idx} ({Path(sf).stem}) ===")
            row_count = 0
            for row in sh_root.iter():
                if row.tag.rsplit("}", 1)[-1] != "row":
                    continue
                vals: list[str] = []
                for c in row:
                    if c.tag.rsplit("}", 1)[-1] != "c":
                        continue
                    c_type = c.attrib.get("t", "")
                    val_str = ""
                    if c_type == "inlineStr":
                        parts = [el.text for el in c.iter() if el.tag.rsplit("}", 1)[-1] == "t" and el.text]
                        val_str = "".join(parts)
                    else:
                        v_el = next((el for el in c if el.tag.rsplit("}", 1)[-1] == "v"), None)
                        raw_v = (v_el.text or "") if v_el is not None else ""
                        if c_type == "s" and raw_v.isdigit():
                            si_idx = int(raw_v)
                            val_str = shared_strings[si_idx] if 0 <= si_idx < len(shared_strings) else raw_v
                        else:
                            val_str = raw_v
                    vals.append(val_str.strip())
                if any(vals):
                    out_lines.append(" | ".join(vals))
                    row_count += 1
                    if row_count >= MAX_XLSX_ROWS_PER_SHEET:
                        out_lines.append(f"... [лист обрезан на {MAX_XLSX_ROWS_PER_SHEET} строках]")
                        break
    return _clip("\n".join(out_lines), max_chars)


def _fallback_extract_pdf_text(data: bytes) -> str:
    """Minimal stdlib PDF text-stream fallback when `pypdf` is unavailable (bounded decompression)."""
    chunks: list[str] = []
    candidates: list[bytes] = [data]
    total_decompressed = 0
    for m in re.finditer(rb"stream\r?\n(.*?)\r?\nendstream", data, re.DOTALL):
        raw_stream = m.group(1)
        if total_decompressed >= MAX_ARCHIVE_MEMBER_BYTES:
            break
        try:
            dobj = zlib.decompressobj()
            decompressed = dobj.decompress(raw_stream, MAX_PDF_STREAM_BYTES)
            if not dobj.eof:
                # Skip oversized binary/image/bomb stream cleanly instead of aborting the whole PDF
                continue
            total_decompressed += len(decompressed)
            candidates.append(decompressed)
        except Exception:
            candidates.append(raw_stream[:MAX_PDF_STREAM_BYTES])

    for blob in candidates:
        for bt in re.finditer(rb"BT(.*?)ET", blob, re.DOTALL):
            seg = bt.group(1)
            for lit in re.finditer(rb"\(([^()\\]*(?:\\.[^()\\]*)*)\)\s*Tj", seg):
                raw_s = lit.group(1).replace(rb"\(", b"(").replace(rb"\)", b")").replace(rb"\\", b"\\")
                txt = raw_s.decode("latin-1", errors="ignore").strip()
                if txt:
                    chunks.append(txt)
    return "\n".join(chunks)


def extract_pdf_text(path: Path, *, max_chars: int = 16000) -> str:
    file_size = path.stat().st_size
    if file_size > MAX_PDF_FILE_BYTES:
        raise ValueError(f"PDF превышает лимит {MAX_PDF_FILE_BYTES // (1024 * 1024)} МБ")

    try:
        from pypdf import PdfReader  # type: ignore[import-not-found]
    except Exception:
        PdfReader = None  # type: ignore[assignment]

    if PdfReader is not None:
        reader = PdfReader(str(path))
        pages_out: list[str] = []
        total = len(reader.pages)
        for i, page in enumerate(reader.pages[:MAX_PDF_PAGES], 1):
            txt = (page.extract_text() or "").strip()
            if txt:
                pages_out.append(f"[Страница {i}/{total}]\n{txt}")
        if total > MAX_PDF_PAGES:
            pages_out.append(f"... [показано {MAX_PDF_PAGES} из {total} страниц]")
        return _clip("\n\n".join(pages_out), max_chars)

    if file_size > MAX_ARCHIVE_MEMBER_BYTES:
        raise ValueError("PDF превышает лимит 16 MB для встроенного парсера")
    raw_bytes = path.read_bytes()
    return _clip(_fallback_extract_pdf_text(raw_bytes), max_chars)


def extract_document_text(path: Path, *, max_chars: int = 16000) -> str:
    ext = path.suffix.lower()
    if ext == ".docx":
        return extract_docx_text(path, max_chars=max_chars)
    if ext == ".xlsx":
        return extract_xlsx_text(path, max_chars=max_chars)
    if ext == ".pdf":
        return extract_pdf_text(path, max_chars=max_chars)
    raise ValueError(f"Неподдерживаемый формат документа: '{ext}'. Поддерживаются: .pdf, .docx, .xlsx")
