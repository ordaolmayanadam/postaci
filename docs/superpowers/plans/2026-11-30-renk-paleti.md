# Renk paleti (tutarlılık) uygulama planı

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Amaç:** Arayüzdeki sabit renkler Windows tema renklerine ya da gömülü bir JSON renk setine bağlanır. Açık, koyu ve yüksek karşıtlık temalarının hepsinde tutarlı görünür.

**Mimari:**
- `ExchangeMail.ViewModels/Theming` altında `ColorSet` modeli ve JSON okuyucu bulunur. Varsayılan set gömülü kaynak olarak gelir.
- ViewModel'ler renk değil `StatusKind` verir.
- App tarafında `Palette` yardımcısı durumu renge çevirir: öğenin temasına göre setin `light` ya da `dark` değeri, yüksek karşıtlıkta sistem rengi.
- Vurguya, kırmızıya ve çizgiye dayanan renkler `App.xaml`'deki `ThemeResource` stillerinden gelir.

**Teknoloji:** WinUI 3, C#/.NET, System.Text.Json, xUnit.

**Tasarım notu:** `docs/superpowers/specs/2026-11-30-renk-paleti-design.md`

## Genel kısıtlar

- **JSON biçimi ve değerler:** Tasarım notundaki "JSON biçimi" bölümünden birebir alınır. Renkler yalnızca `#RRGGBB`.
- **Yüksek karşıtlık:**
  - meşgul, belirsiz ve ofis dışı `SystemColorHighlightColor`;
  - müsait ve iptal `SystemColorGrayTextColor`;
  - yarı saydam ton yok.
- **Takvimde bugün:**
  - başlık `AccentFillColorDefaultBrush` zemin ve `TextOnAccentFillColorPrimaryBrush` yazı, köşe 4, dolgu 6,1;
  - sütun tonu vurgu, opaklık 0.08 (yüksek karşıtlıkta 0).
- **Diğer renkler:**
  - "Şimdi" çizgisi: `SystemFillColorCriticalBrush`
  - Izgara çizgileri, uygunluk izi, düzenleyici ayırıcısı: `DividerStrokeColorDefaultBrush`
  - Hafta sonu sütunu: `SubtleFillColorTertiaryBrush`
  - Öneri bandı: vurgu kenarı 1.5, aynı rengin 0.2 opaklıkta dolgusu (yüksek karşıtlıkta 0)
- **Renk alma kuralı:** Kodla çizilen öğe Postacı'nın tema ayarını izlemeli. Fırça ya `ThemeResource` içeren stilden ya da `Palette` yardımcısından gelir; tema fırçası koddan `Application.Current.Resources[...]` ile alınmaz. Sistem yüksek karşıtlık renkleri temadan bağımsız olduğu için istisnadır.
- **Dosya kuralları:** XAML ve C# dosyaları BOM'suz UTF-8, LF satır sonu.
- **Commit:** Yalnızca kullanıcı söylediğinde. Mesaj Türkçe, sonunda `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- **Derleme:** Debug derlemesi için Postacı Dev kapalı olmalı. Açıksa kullanıcıdan kapatmasını iste, sen kapatma.

## Gözden geçirmede dikkat

1. **Postacı teması Windows'tan farklıyken** (örneğin Windows açık, Postacı koyu) çipler, bugün etiketi ve uygunluk görünümü Postacı'nın temasında çizilmeli. Görev 3'te kontrol edilir.
2. **Uygulama açıkken tema ayarı değişince** takvim yeni renklerle yeniden çizilmeli. Görev 2'de `ActualThemeChanged`, Görev 3'te görüntüyle kontrol edilir.
3. **İptal edilmiş ve seçili çip:** İptal kırmızısı ve 0.55 opaklık korunmalı. Seçili çip çerçevesi görünmeli. Görev 3'te kontrol edilir.
4. **Kısmi ya da bozuk bir set** uygulamayı çökertmemeli. Eksik anahtar varsayılandan gelir, hatalı değer anahtar adıyla `FormatException` verir. Görev 1'deki testler sabitler.
5. **Koyu zemin değişince `DarkMessageColors`** yeni zemine göre hesaplamalı. Görev 1'de `DarkMessageTests` çalıştırılır.

---

### Görev 1: Renk seti, durum türü ve koyu zemin (ViewModels)

**Dosyalar:**
- Oluştur:
  - `src/ExchangeMail.ViewModels/Theming/ColorSet.cs`
  - `src/ExchangeMail.ViewModels/Theming/Windows.json`: `EmbeddedResource`, csproj'a eklenir
  - `src/ExchangeMail.ViewModels/StatusKind.cs`
- Değiştir:
  - `src/ExchangeMail.ViewModels/CalendarViewModel.cs` (`CalendarEntryViewModel`, satır ~466–478)
  - `src/ExchangeMail.ViewModels/MailFormat.cs:93`
- Test: `tests/ExchangeMail.Core.Tests/ColorSetTests.cs` (yeni)

**Arayüzler:**
- **Üretir:**
  - `public enum StatusKind { Busy, Tentative, Away, Free, Cancelled }`
  - `public static class StatusKinds { public static StatusKind Of(FreeBusyStatus status, bool cancelled = false); }`
  - `public sealed record ColorSetValues(string StatusBusy, string StatusTentative, string StatusAway, string StatusFree, string StatusCancelled, string MessageBackground)`
    - Yöntemi: `public string Status(StatusKind kind)`
  - `public sealed record ColorSet(string Name, ColorSetValues Light, ColorSetValues Dark)`
    - `public static ColorSet Default { get; }`: gömülü `Windows.json`, bir kez okunur.
    - `public static ColorSet Parse(string json)`: Eksik anahtarlar `Default`'tan gelir. `Default`'un kendisi okunurken tüm anahtarlar zorunludur. Bilinmeyen anahtarlar yok sayılır. Bozuk JSON, kök nesne değil ya da renk `#RRGGBB` değil durumunda `FormatException` fırlatır; renk hatasında mesaj JSON anahtarını içerir (örn. `dark.statusBusy`).
  - `CalendarEntryViewModel.Status` (`StatusKind`)
  - `MailFormat.DarkPageBackground`: `const` yerine `public static string DarkPageBackground => ColorSet.Default.Dark.MessageBackground;`
- **Bu görevde kalan:** `CalendarEntryViewModel.StatusColor` henüz silinmez, Görev 2'de silinir. App bu görevden sonra da derlenir.

- [ ] **Adım 1: Başarısız testleri yaz**

```csharp
public class ColorSetTests
{
    [Theory]
    [InlineData(FreeBusyStatus.Busy, false, StatusKind.Busy)]
    [InlineData(FreeBusyStatus.Tentative, false, StatusKind.Tentative)]
    [InlineData(FreeBusyStatus.OOF, false, StatusKind.Away)]
    [InlineData(FreeBusyStatus.Free, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.WorkingElsewhere, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.NoData, false, StatusKind.Free)]
    [InlineData(FreeBusyStatus.Busy, true, StatusKind.Cancelled)]
    [InlineData(FreeBusyStatus.Free, true, StatusKind.Cancelled)]
    public void A_status_kind_follows_free_busy_and_cancellation(FreeBusyStatus status, bool cancelled, StatusKind expected) =>
        Assert.Equal(expected, StatusKinds.Of(status, cancelled));

    [Fact]
    public void The_default_set_keeps_todays_colors()
    {
        var set = ColorSet.Default;
        Assert.Equal("Windows", set.Name);
        foreach (var values in new[] { set.Light, set.Dark })
        {
            Assert.Equal("#0F6CBD", values.Status(StatusKind.Busy));
            Assert.Equal("#C19C00", values.Status(StatusKind.Tentative));
            Assert.Equal("#8764B8", values.Status(StatusKind.Away));
            Assert.Equal("#8A8A8A", values.Status(StatusKind.Free));
            Assert.Equal("#C42B1C", values.Status(StatusKind.Cancelled));
        }
        Assert.Equal("#FFFFFF", set.Light.MessageBackground);
        Assert.Equal("#2C2C2C", set.Dark.MessageBackground);
        Assert.Equal("#2C2C2C", MailFormat.DarkPageBackground);
    }

    [Fact]
    public void A_partial_set_takes_the_rest_from_the_default()
    {
        var set = ColorSet.Parse("""{ "name": "Mine", "dark": { "statusBusy": "#112233" } }""");
        Assert.Equal("Mine", set.Name);
        Assert.Equal("#112233", set.Dark.StatusBusy);
        Assert.Equal("#C19C00", set.Dark.StatusTentative);
        Assert.Equal(ColorSet.Default.Light, set.Light);
    }

    [Fact]
    public void Unknown_keys_are_ignored() =>
        Assert.Equal("#112233", ColorSet.Parse("""{ "future": 1, "light": { "statusBusy": "#112233", "accent": "#000000" } }""").Light.StatusBusy);

    [Theory]
    [InlineData("""{ "dark": { "statusBusy": "blue" } }""", "dark.statusBusy")]
    [InlineData("""{ "light": { "statusFree": "#12345" } }""", "light.statusFree")]
    public void A_bad_color_names_its_key(string json, string key) =>
        Assert.Contains(key, Assert.Throws<FormatException>(() => ColorSet.Parse(json)).Message);

    [Theory]
    [InlineData("not json")]
    [InlineData("[1, 2]")]
    public void A_broken_file_is_a_format_error(string json) =>
        Assert.Throws<FormatException>(() => ColorSet.Parse(json));
}
```

- [ ] **Adım 2: Çalıştır, başarısız olduğunu gör**
  - Komut: `dotnet test tests/ExchangeMail.Core.Tests --filter ColorSetTests`
  - Beklenen: Derleme hatası (`StatusKind`, `ColorSet` yok).

- [ ] **Adım 3: Uygula**
  - `StatusKind.cs`: `cancelled` her durumdan önce gelir.
  - `ColorSet.cs` ve `Windows.json`: `JsonDocument` ile okunur. Anahtarlar camelCase, büyük-küçük harfe duyarlı. Renk denetimi `^#[0-9A-Fa-f]{6}$`.
  - `CalendarEntryViewModel.Status` eklenir. Yanlış yerdeki "Colour of the side bar…" yorumu kaldırılır.
  - `MailFormat.DarkPageBackground` özelliğe çevrilir. `const` olmaktan çıkınca kullanıldığı yerler derlenmeye devam etmeli; `DarkMessageColors` bir `static readonly` alanda okuyor, bu sorun değil.

- [ ] **Adım 4: Çalıştır, geçtiğini gör**
  - Komut: `dotnet test tests/ExchangeMail.Core.Tests`
  - Beklenen: Tüm testler geçer, `DarkMessageTests` dahil.

### Görev 2: Palet yardımcısı, stiller ve görünümler (App)

**Dosyalar:**
- Oluştur:
  - `src/ExchangeMail.App/Helpers/Palette.cs`
  - `src/ExchangeMail.App/Controls/StatusSwatch.cs`
- Değiştir:
  - `src/ExchangeMail.App/App.xaml`: tema sözlükleri ve stiller
  - `src/ExchangeMail.App/Controls/WeekGridView.cs`: satır 31–36, 143, 182, 204–214, 316–332
  - `src/ExchangeMail.App/Controls/AvailabilityView.cs`: satır 20–22, 77–96, 117, 131–137
  - `src/ExchangeMail.App/Controls/HtmlEditor.cs`: satır 304–309
  - `src/ExchangeMail.App/Helpers/WebViewTheme.cs`: satır 16–19
  - `src/ExchangeMail.App/Views/CalendarPage.xaml:149`
  - `src/ExchangeMail.ViewModels/CalendarViewModel.cs`: `StatusColor` silinir

**Arayüzler:**
- **Kullanır:** `StatusKind`, `StatusKinds.Of`, `ColorSet.Default`, `ColorSetValues.Status`, `CalendarEntryViewModel.Status` (Görev 1).
- **Üretir:**
  - **`Palette` yardımcısı:** `internal static class Palette`
    - `public static bool IsHighContrast { get; }`: `new AccessibilitySettings().HighContrast`
    - `public static Color Status(StatusKind kind, FrameworkElement source)`:
      - Yüksek karşıtlıkta `Application.Current.Resources["SystemColorHighlightColor"]` ya da `["SystemColorGrayTextColor"]`.
      - Değilse `Ui.ThemeOf(source)` koyuysa `ColorSet.Default.Dark`, açıksa `.Light`. Hex `Ui`'deki mevcut ayrıştırmayla çevrilir.
    - `public static SolidColorBrush StatusBrush(StatusKind kind, FrameworkElement source, byte alpha = 0xFF)`: Yüksek karşıtlıkta `alpha` yok sayılır.
  - **`StatusSwatch`:** `public sealed partial class StatusSwatch : UserControl`, `StatusKind Status` bağımlılık özelliği. İçeriği `RadiusX/Y = 2` olan bir `Rectangle`. `Status` değişince ve `ActualThemeChanged`'de dolguyu yeniler.
  - **`App.xaml` tema sözlükleri:** `Default`, `Light` ve `HighContrast` içinde `x:Double` olarak `TodayColumnWashOpacity` (0.08 / 0.08 / 0) ve `ProposalFillOpacity` (0.2 / 0.2 / 0).
  - **`App.xaml` stilleri:**

    | Stil | Tür | Ayar |
    |---|---|---|
    | `TodayHeaderStyle` | Border | zemin `AccentFillColorDefaultBrush`, köşe 4, dolgu 6,1, ortada |
    | `TodayHeaderTextStyle` | TextBlock | yazı `TextOnAccentFillColorPrimaryBrush`, SemiBold |
    | `TodayColumnWashStyle` | Border | zemin vurgu, opaklık `{ThemeResource TodayColumnWashOpacity}`, `IsHitTestVisible=False` |
    | `WeekendColumnStyle` | Grid | zemin `SubtleFillColorTertiaryBrush` |
    | `CalendarHourLineStyle` | Border | kenar `DividerStrokeColorDefaultBrush`, kalınlık 1,0,0,1 |
    | `NowLineStyle` | Rectangle | dolgu `SystemFillColorCriticalBrush`, yükseklik 2 |
    | `AvailabilityTrackStyle` | Canvas | zemin `DividerStrokeColorDefaultBrush` |
    | `ProposalEdgeStyle` | Rectangle | kenar vurgu, kalınlık 1.5 |
    | `ProposalFillStyle` | Rectangle | dolgu vurgu, opaklık `{ThemeResource ProposalFillOpacity}` |
    | `EditorSeparatorStyle` | Border | zemin `DividerStrokeColorDefaultBrush` |

- [ ] **Adım 1: `App.xaml`**
  - Tema sözlükleri ve stiller eklenir. Her grubun başında, dosyadaki mevcut düzen gibi kısa bir yorum olsun.

- [ ] **Adım 2: `Palette.cs` ve `StatusSwatch.cs`**
  - Yukarıdaki imzalarla yazılır.

- [ ] **Adım 3: `WeekGridView`**
  - Beş sabit fırçayı sil.
  - **Bugün başlığı:** `TextBlock`, `TodayHeaderStyle`'lı bir `Border` içine konur ve `TodayHeaderTextStyle` alır.
  - **Saat çizgileri:** `CalendarHourLineStyle`.
  - **Sütun:**
    - Hafta sonu `WeekendColumnStyle`.
    - Bugün `TodayColumnWashStyle`'lı bir `Border`, sütun ızgarasının ilk çocuğu olarak eklenir.
  - **Şimdi çizgisi:** `NowLineStyle`.
  - **Çip:**
    - Zemin `Palette.StatusBrush(entry.Status, this, selected ? 0x66 : 0x33)`, sol şerit `Palette.StatusBrush(entry.Status, this)`.
    - `Palette.IsHighContrast` iken: zemin yok, seçili değilse dört kenarda 2 kalınlıkta durum rengi.
  - **Yeniden çizim:** Kurucuda `ActualThemeChanged += (_, _) => Render();`.

- [ ] **Adım 4: `AvailabilityView`**
  - Üç sabit fırçayı ve `StatusColor`'ı sil.
  - İz `AvailabilityTrackStyle` alır.
  - Bloklar ve açıklama kareleri `Palette.StatusBrush(StatusKinds.Of(busy.Status), this)` kullanır.
  - Öneri iki dikdörtgen olur, altta `ProposalFillStyle`, üstte `ProposalEdgeStyle`. İkisi de `blocks` listesine eklenir.

- [ ] **Adım 5: Kalan yerler**
  - `HtmlEditor` ayırıcısı `EditorSeparatorStyle` alır. Yerel `Background` kaldırılır.
  - `WebViewTheme.DarkPage` her çağrıda `MailFormat.DarkPageBackground`'dan çevrilir; `static readonly` kopyası kalmaz.
  - `CalendarPage.xaml:149`: `<controls:StatusSwatch Status="{x:Bind Status}" />`. Ad alanı yoksa eklenir.
  - `CalendarEntryViewModel.StatusColor` silinir.
  - `Ui.Brush(string, byte)` artık kullanılmıyorsa silinir.

- [ ] **Adım 6: Derle ve test et**
  - Postacı Dev'in kapalı olduğunu doğrula.
  - Komut: `dotnet build src/ExchangeMail.App -c Debug -p:Platform=x64` ve `dotnet test tests/ExchangeMail.Core.Tests`
  - Beklenen: Derleme başarılı, tüm testler geçer.
  - Komut: `grep -rn "ColorHelper.FromArgb\|#0F6CBD\|#C42B1C\|#38353C" src --include=*.cs --include=*.xaml | grep -v /obj/`
  - Beklenen: Yalnızca `Ui.Brush` gövdesi, `HtmlEditor`'ın metin renk listesi (belge renkleri) ve demo verisi.

### Görev 3: Demoda doğrulama

**Dosyalar:** Kod değişmez. Görüntüler scratchpad'e kaydedilir.

- [ ] **Adım 1: Koyu demo**
  - `--demo --demo-theme=dark` ile başlat.
  - Takvim haftalık görünümü: bugün etiketi, sütun tonu, şimdi çizgisi, çipler, seçili ve iptal edilmiş çip.
  - Uygunluk görünümü: iz, bloklar, öneri bandı.
  - Açık ileti: zemin kartla aynı ton.
  - Yeni ileti ayırıcısı.
- [ ] **Adım 2: Açık demo**
  - `--demo-theme=light` ile aynı ekranlar.
- [ ] **Adım 3: Tema değişimi**
  - Demo açıkken Ayarlar'dan temayı değiştir, takvimde görüntü al.
- [ ] **Adım 4: Yüksek karşıtlık**
  - Windows ayarını kendin değiştirme. Kullanıcıya denemek isteyip istemediğini sor, istemezse doğrulanmadı diye raporla.
- [ ] **Adım 5: Raporla**
  - Görüntüleri yalnızca demo verisiyle gönder.
  - Commit için kullanıcının onayını iste.
