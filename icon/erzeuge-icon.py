"""Erzeugt teams-sync.ico (16–256 px, jede Größe eigens gezeichnet) und Vorschaubilder.

Motiv: Teams-Lila als Grund, weißes Kalenderblatt mit Google-blauem Kopf,
rundes Abzeichen mit zwei Sync-Pfeilen (Google-Blau/-Grün).
Aufruf: python erzeuge-icon.py   (schreibt neben dieses Skript)
"""
import math
import os
from PIL import Image, ImageChops, ImageDraw, ImageFilter

HIER = os.path.dirname(os.path.abspath(__file__))
SS = 8  # Überabtastung

TEAMS_DUNKEL = (70, 78, 184)
TEAMS_HELL = (127, 133, 245)
TEAMS = (91, 95, 199)
G_BLAU = (66, 133, 244)
G_BLAU_DUNKEL = (26, 115, 232)
G_GRUEN = (52, 168, 83)
GRAU = (218, 220, 224)
WEISS = (255, 255, 255)


def maske_rund(n, box, r):
    m = Image.new("L", (n, n), 0)
    ImageDraw.Draw(m).rounded_rectangle(box, radius=r, fill=255)
    return m


_verlauf_cache = {}


def verlauf(n, a, b):
    """Diagonaler Verlauf von a (oben links) nach b (unten rechts)."""
    key = (n, a, b)
    if key not in _verlauf_cache:
        m = 128
        g = Image.new("RGB", (m, m))
        px = g.load()
        for y in range(m):
            for x in range(m):
                t = (x + y) / (2 * (m - 1))
                px[x, y] = tuple(round(a[i] + (b[i] - a[i]) * t) for i in range(3))
        _verlauf_cache[key] = g.resize((n, n), Image.BICUBIC)
    return _verlauf_cache[key]


def pfeil_bogen(d, cx, cy, r, w, von, bis, farbe, kopf):
    """Bogen im Uhrzeigersinn von 'von' bis 'bis' (Grad, 0 = 3 Uhr) mit Pfeilspitze am Ende."""
    d.arc([cx - r, cy - r, cx + r, cy + r], start=von, end=bis, fill=farbe, width=round(w))
    # runde Kappe am Anfang
    a = math.radians(von)
    mx, my = cx + (r - w / 2) * math.cos(a), cy + (r - w / 2) * math.sin(a)
    d.ellipse([mx - w / 2, my - w / 2, mx + w / 2, my + w / 2], fill=farbe)
    # Spitze am Ende, tangential im Uhrzeigersinn
    e = math.radians(bis)
    rm = r - w / 2
    px, py = cx + rm * math.cos(e), cy + rm * math.sin(e)
    tx, ty = -math.sin(e), math.cos(e)      # Tangente
    nx, ny = math.cos(e), math.sin(e)       # radial
    spitze = (px + tx * kopf * 1.05, py + ty * kopf * 1.05)
    aussen = (px + nx * kopf * 0.95 - tx * kopf * 0.15, py + ny * kopf * 0.95 - ty * kopf * 0.15)
    innen = (px - nx * kopf * 0.95 - tx * kopf * 0.15, py - ny * kopf * 0.95 - ty * kopf * 0.15)
    d.polygon([spitze, aussen, innen], fill=farbe)


def zeichne(groesse):
    n = groesse * SS
    u = lambda v: v * n  # Einheit 0..1 -> Pixel
    klein = groesse <= 24
    mittel = groesse <= 40

    bild = Image.new("RGBA", (n, n), (0, 0, 0, 0))

    # 1) Grund: abgerundetes Quadrat mit Teams-Verlauf
    rand = 0.02 if klein else 0.04
    grund = maske_rund(n, [u(rand), u(rand), u(1 - rand), u(1 - rand)], u(0.22))
    bild.paste(verlauf(n, TEAMS_DUNKEL, TEAMS_HELL), (0, 0), grund)
    # leichter Glanz oben
    glanz = Image.new("L", (n, n), 0)
    ImageDraw.Draw(glanz).ellipse([u(-0.3), u(-0.75), u(1.3), u(0.42)], fill=26)
    bild = Image.alpha_composite(bild, Image.merge("RGBA", [Image.new("L", (n, n), 255)] * 3 + [ImageChops.multiply(glanz, grund)]))

    # 2) Kalenderblatt
    if klein:
        kx0, ky0, kx1, ky1, kopf_bis = 0.12, 0.16, 0.74, 0.76, 0.36
    else:
        kx0, ky0, kx1, ky1, kopf_bis = 0.16, 0.20, 0.72, 0.76, 0.36
    kr = u(0.08)
    if not klein:  # weicher Schatten
        sch = Image.new("L", (n, n), 0)
        ImageDraw.Draw(sch).rounded_rectangle([u(kx0), u(ky0 + 0.025), u(kx1), u(ky1 + 0.025)], radius=kr, fill=90)
        sch = sch.filter(ImageFilter.GaussianBlur(u(0.025)))
        bild = Image.alpha_composite(bild, Image.merge("RGBA", [Image.new("L", (n, n), 20)] * 3 + [sch]))
    blatt = maske_rund(n, [u(kx0), u(ky0), u(kx1), u(ky1)], kr)
    bild.paste(WEISS, (0, 0), blatt)
    oben = Image.new("L", (n, n), 0)
    ImageDraw.Draw(oben).rectangle([0, 0, n, u(kopf_bis)], fill=255)
    kopfmaske = ImageChops.multiply(blatt, oben)
    bild.paste(verlauf(n, G_BLAU, G_BLAU_DUNKEL), (0, 0), kopfmaske)

    d = ImageDraw.Draw(bild)
    # Ringe
    if not klein:
        for rx in (0.30, 0.58):
            d.rounded_rectangle([u(rx - 0.022), u(ky0 - 0.05), u(rx + 0.022), u(ky0 + 0.06)], radius=u(0.022), fill=(236, 237, 252))
    # Raster mit „heute“ in Teams-Lila
    if not klein:
        reihen = 2 if mittel else 3
        spalten = 3
        zelle = 0.085 if not mittel else 0.10
        luecke = 0.035 if not mittel else 0.04
        x0 = kx0 + 0.06
        y0 = kopf_bis + (0.06 if not mittel else 0.07)
        for r_ in range(reihen):
            for s_ in range(spalten):
                x, y = x0 + s_ * (zelle + luecke), y0 + r_ * (zelle + luecke)
                farbe = TEAMS if (r_, s_) == (0, 1) else GRAU
                if not mittel and (r_, s_) in ((2, 2), (2, 1), (1, 2)):
                    continue  # Platz für das Abzeichen
                if mittel and (r_, s_) in ((1, 2),):
                    continue
                d.rounded_rectangle([u(x), u(y), u(x + zelle), u(y + zelle)], radius=u(0.02), fill=farbe)
    else:
        d.rounded_rectangle([u(kx0 + 0.09), u(kopf_bis + 0.09), u(kx0 + 0.26), u(kopf_bis + 0.24)], radius=u(0.03), fill=TEAMS)

    # 3) Sync-Abzeichen unten rechts
    cx, cy = (u(0.695), u(0.695)) if klein else (u(0.70), u(0.70))
    rb = u(0.27 if klein else 0.235)
    # Abstand zum Blatt in Hintergrundfarbe (ausgestanzt wirkt sauberer)
    ring = Image.new("L", (n, n), 0)
    ImageDraw.Draw(ring).ellipse([cx - rb - u(0.035), cy - rb - u(0.035), cx + rb + u(0.035), cy + rb + u(0.035)], fill=255)
    bild.paste(verlauf(n, TEAMS_DUNKEL, TEAMS_HELL), (0, 0), ImageChops.multiply(ring, blatt))
    if not klein:
        sch = Image.new("L", (n, n), 0)
        ImageDraw.Draw(sch).ellipse([cx - rb, cy - rb + u(0.02), cx + rb, cy + rb + u(0.02)], fill=110)
        sch = sch.filter(ImageFilter.GaussianBlur(u(0.02)))
        bild = Image.alpha_composite(bild, Image.merge("RGBA", [Image.new("L", (n, n), 15)] * 3 + [sch]))
        d = ImageDraw.Draw(bild)
    d.ellipse([cx - rb, cy - rb, cx + rb, cy + rb], fill=WEISS)

    rp = rb * (0.66 if not klein else 0.62)
    w = rb * (0.24 if not klein else 0.36)
    kopf = rb * (0.30 if not klein else 0.40)
    pfeil_bogen(d, cx, cy, rp + w / 2, w, 200, 330, G_BLAU, kopf)
    pfeil_bogen(d, cx, cy, rp + w / 2, w, 20, 150, G_GRUEN, kopf)

    return bild.resize((groesse, groesse), Image.LANCZOS)


def main():
    groessen = [16, 20, 24, 32, 40, 48, 64, 96, 128, 256]
    bilder = {g: zeichne(g) for g in groessen}
    ico = os.path.join(HIER, "teams-sync.ico")
    bilder[256].save(ico, format="ICO", sizes=[(g, g) for g in groessen],
                     append_images=[bilder[g] for g in groessen if g != 256])
    bilder[256].save(os.path.join(HIER, "teams-sync-256.png"))

    # Vorschau: alle Größen auf hellem und dunklem Grund, kleine zusätzlich 4x vergrößert
    breite = sum(groessen) + 20 * (len(groessen) + 1)
    vor = Image.new("RGB", (breite, 2 * 300 + 260), (243, 243, 243))
    dunkel = Image.new("RGB", (breite, 300), (32, 32, 32))
    vor.paste(dunkel, (0, 300))
    x = 20
    for g in groessen:
        vor.paste(bilder[g], (x, 150 - g // 2), bilder[g])
        vor.paste(bilder[g], (x, 450 - g // 2), bilder[g])
        x += g + 20
    x = 20
    for g in (16, 20, 24, 32, 48):
        gross = bilder[g].resize((g * 4, g * 4), Image.NEAREST)
        vor.paste(gross, (x, 620), gross)
        x += g * 4 + 30
    vor.save(os.path.join(HIER, "vorschau.png"))
    print("geschrieben:", ico, os.path.getsize(ico), "Bytes")


if __name__ == "__main__":
    main()
