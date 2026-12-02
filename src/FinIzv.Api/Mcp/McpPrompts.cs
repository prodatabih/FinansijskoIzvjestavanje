using System.ComponentModel;
using ModelContextProtocol.Server;

namespace FinIzv.Api.Mcp;

/// <summary>
/// Unaprijed pripremljeni stručni MCP prompt šabloni za eksterne AI klijente (Specifikacija 5.3).
/// </summary>
[McpServerPromptType]
public sealed class McpPrompts
{
    [McpServerPrompt(Name = "mjesecni_cfo_izvjestaj")]
    [Description("Vodi AI klijenta da povuče mjesečni pregled, KPI-jeve i anomalije te sastavi izvršni sažetak za direktora.")]
    public static string MjesecniCfoIzvjestaj(
        [Description("Naziv ili šifra firme.")] string firma,
        [Description("Period izvještavanja (npr. 2026-03).")] string period) =>
        $"""
        Pripremi kratki menadžerski sažetak za direktora firme "{firma}" za period {period} na bosanskom jeziku (ijekavica).
        Koraci:
        1. Pozovi alat `firme` da pronađeš Id firme "{firma}" i `periodi` da pronađeš Id perioda {period} (i prethodnog perioda za poređenje).
        2. Pozovi `mjesecni_pregled`, `pokazatelji_poslovanja` i `anomalije_knjizenja`.
        3. Koristi ISKLJUČIVO brojeve koje vrate alati — nikada ne sabiraj niti računaj nove brojke.
        4. Strukturiši odgovor u 4 sekcije: Ključni rezultati, Likvidnost i obrtni kapital, Upozorenja i rizici, Preporuke za naredni mjesec.
        """;

    [McpServerPrompt(Name = "godisnje_biljeske")]
    [Description("Kombinuje aktivnu poslovnu politiku i determinističke godišnje bilanse za izradu nacrta Bilješki uz FI.")]
    public static string GodisnjeBiljeske(
        [Description("Naziv ili šifra firme.")] string firma,
        [Description("Fiskalna godina (npr. 2025).")] int godina) =>
        $"""
        Sastavi pregledan nacrt Bilješki uz godišnje finansijske izvještaje za firmu "{firma}" za {godina}. godinu na bosanskom (ijekavica).
        Koraci:
        1. Pronađi firmu (`firme`) i godišnji period (`periodi`).
        2. Povuči `poslovna_politika` za {godina}. godinu, zatim `finansijski_izvjestaj` (BalanceSheet i IncomeStatement), `novcani_tokovi` i `promjene_na_kapitalu`.
        3. Poveži pravila iz poslovne politike (amortizacija, zalihe, prihodi, prag materijalnosti) sa tačnim determinističkim pozicijama iz bilansa.
        """;

    [McpServerPrompt(Name = "analiza_rizika_potrazivanja")]
    [Description("Analizira rizične kupce, starosnu strukturu potraživanja (aging) i DSO iz analitičkih kartica konta.")]
    public static string AnalizaRizikaPotrazivanja(
        [Description("Naziv ili šifra firme.")] string firma,
        [Description("Period izvještavanja.")] string period) =>
        $"""
        Uradi analizu naplativosti i rizika potraživanja za firmu "{firma}" za period {period}.
        Koraci:
        1. Pronađi firmu (`firme`) i period (`periodi`).
        2. Pozovi `starosna_struktura` (strana=Receivables), `top_partneri` (strana=Customers) i `pokazatelji_poslovanja` (za DSO).
        3. Izdvoji kupce sa otvorenim stavkama starijim od 60 i 90 dana i predloži konkretne korake naplate ili ispravke vrijednosti.
        """;
}
