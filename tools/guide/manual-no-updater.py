"""Makes docs/TABTAK-User-Manual-no-updater.pdf, the manual inside the no-updater edition, from the manual:
the parts about the updater are taken out. Run it again whenever docs/TABTAK-User-Manual.pdf changes.
    pip install pymupdf && python3 -I tools/guide/manual-no-updater.py
It finds its places by their text, and stops when one is gone."""
import os, sys
import pymupdf

here = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "..", "docs")
d = pymupdf.open(os.path.join(here, "TABTAK-User-Manual.pdf"))
grey = (0.15, 0.15, 0.15)


def find(text, start=0):
    for n in range(start, d.page_count):
        for r in d[n].search_for(text):
            return n, r
    sys.exit("not found in the manual: " + text)


def wipe(page, rect):
    page.add_redact_annot(rect, fill=(1, 1, 1))
    page.apply_redactions(images=pymupdf.PDF_REDACT_IMAGE_REMOVE, graphics=pymupdf.PDF_REDACT_LINE_ART_NONE)


def put(page, rect, html):
    css = "* {font-family: sans-serif; font-size: 10.5px; line-height: 1.35; color: #262626;} h3 {font-family: serif; font-size: 12.5px; font-weight: normal;} p {margin: 0 0 8px 0;}"
    if page.insert_htmlbox(rect, html, css=css, scale_low=1)[0] < 0:
        sys.exit("text does not fit: " + html[:40])


# The "Update" to "Update by hand" sections: from below "Install" on one page to above "Connect to Arma" two on.
first, top = find("TABTAK checks for a new version")
last, after = find("Connect to Arma", first + 1)
p = d[first]
wipe(p, pymupdf.Rect(40, top.y0 - 30, p.rect.width - 40, 800))
put(p, pymupdf.Rect(46, top.y0 - 28, 550, 800),
    "<h3>Update</h3><p>This edition of TABTAK has no updater. It never looks for a newer version and can't install one.</p>"
    "<p>To update, close TABTAK, copy everything in a newer no-updater zip over the old files in your TABTAK folder, "
    "then start TABTAK again. Your settings, markers, maps, elevation, icon packs and plugins are kept. Keep your old "
    "zip: copying its files back returns you to that version.</p>"
    "<p>On the releases page, take the file ending in <b>-no-updater.zip</b>: the other zip is the edition with the updater.</p>")
wipe(d[last], pymupdf.Rect(40, 40, d[last].rect.width - 40, after.y0 - 8))

# "Download the latest zip" under Install: say which of the two.
n, r = find("Download the latest zip")
line = next(pymupdf.Rect(b[:4]) for b in d[n].get_text("blocks") if pymupdf.Rect(b[:4]).intersects(r))
wipe(d[n], pymupdf.Rect(line.x0 - 1, line.y0 + 1, 550, line.y1 - 1))
put(d[n], pymupdf.Rect(line.x0, line.y0, 550, line.y1 + 6), "1. From the releases page, download the zip whose name ends in <b>-no-updater.zip</b>.")

# The table rows about updates.
for text, left, right in [
    ("A copy of your settings and markers from just before", None, "Made only by the edition with the updater"),
    ("An update was not installed", "No word of a new version", "This edition has no updater. See Install and update."),
    ("A new version gives you trouble", "A new version gives you trouble", "Copy your older zip's files back, then report the bug."),
]:
    n, r = find(text, last + 1)
    p = d[n]
    blocks = [pymupdf.Rect(b[:4]) for b in p.get_text("blocks") if pymupdf.Rect(b[:4]).intersects(r)]
    row = blocks[0]
    spans = [s for b in p.get_text("dict", clip=pymupdf.Rect(0, row.y0, p.rect.width, row.y1))["blocks"] for l in b.get("lines", []) for s in l["spans"]]
    column = min(s["bbox"][0] for s in spans if s["bbox"][0] > 150)
    for x0, x1, new in [(row.x0, column - 8, left), (column, p.rect.width - 48, right)]:
        if new is None:
            continue
        wipe(p, pymupdf.Rect(x0 - 1, row.y0 + 1, x1, row.y1 - 1))
        put(p, pymupdf.Rect(x0, row.y0, x1, row.y1 + 6), new)

# The page between has nothing left on it; number the rest again.
for n in range(last - 1, first, -1):
    d.delete_page(n)
for n, p in enumerate(d):
    for r in p.search_for("/ %d" % (d.page_count + last - first - 1)):
        foot = pymupdf.Rect(480, r.y0 - 3, r.x1 + 2, r.y1 + 3)
        wipe(p, foot)
        p.insert_textbox(pymupdf.Rect(480, r.y0 - 2, r.x1, r.y1 + 8), "%d / %d" % (n + 1, d.page_count), fontsize=7, color=grey, align=2)

out = os.path.join(here, "TABTAK-User-Manual-no-updater.pdf")
d.set_metadata({"title": "TABTAK user manual (no-updater edition)"})
d.save(out, garbage=4, deflate=True)
print("wrote", out, d.page_count, "pages")
