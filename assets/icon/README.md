# Postacı ikonu / Postacı icon

Kaynaklar ve üretim betikleri. Çıktılar `src/ExchangeMail.App/Assets/` altına kopyalanır.
Sources and generator scripts. Outputs are copied to `src/ExchangeMail.App/Assets/`.

```bash
python3 make_svg.py          # postaci*.svg (büyük ve küçük boyut çizimleri, okunmamış rozetli sürüm)
                             # (large and small size drawings, variant with unread badge)
node render.js               # Chromium (Playwright) ile 16–256 px PNG'ler / 16–256 px PNGs via Chromium (Playwright)
node render_msix.js          # MSIX logoları: tüm targetsize-* ve scale-* boyutları (Playwright)
                             # MSIX logos: every targetsize-* and scale-* size (Playwright)
python3 make_ico.py          # Postaci.ico, Postaci-unread.ico (≤128 px BMP, 256 px PNG)
pwsh ./make_tray.ps1         # Tray-dark*.ico, Tray-light*.ico: tek renkli tepsi simgeleri, koyu ve açık görev çubuğu için
                             # (Ayarlar › Uygulama'da açılır; varsayılan tepside Postaci.ico)
                             # monochrome tray icons for a dark and a light taskbar (tray_onizleme.png);
                             # chosen in Settings › Application, the tray shows Postaci.ico by default
```

16–32 px için çizim sadeleştirilmiştir (hareket çizgileri yok, zarf daha büyük, okunmamış noktası daha iri).
For 16–32 px the drawing is simplified (no motion lines, larger envelope, bigger unread dot).

`onizleme.png` tüm boyutların önizlemesidir. / `onizleme.png` is a preview of all sizes.
