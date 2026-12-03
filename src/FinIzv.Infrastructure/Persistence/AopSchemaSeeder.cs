using FinIzv.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Infrastructure.Persistence;

/// <summary>
/// Seed verzionisanih zakonskih AOP šema i sistemskih pravila kontnog okvira za OBA entiteta:
/// - FBiH (FIA kontni okvir: gotovina 20*, kupci 21*, dobavljači 43*)
/// - Republika Srpska (APIF kontni okvir: kupci 20*, gotovina 24*, dobavljači 43*)
/// </summary>
public static class AopSchemaSeeder
{
    public static async Task SeedAsync(AppDbContext db, CancellationToken ct = default)
    {
        await SeedFbihBalanceSheetAsync(db, ct);
        await SeedFbihIncomeStatementAsync(db, ct);
        await SeedRsBalanceSheetAsync(db, ct);
        await SeedRsIncomeStatementAsync(db, ct);
        await SeedDefaultImportTemplatesAsync(db, ct);
    }

    private sealed record LineSpec(
        string Aop,
        string Label,
        string Section,
        int Indent,
        SchemaLineType Type,
        SignConvention Sign,
        string? Formula,
        string[] Patterns);

    private static async Task SeedSchemaIfMissingAsync(
        AppDbContext db,
        string code,
        string name,
        Jurisdiction jurisdiction,
        StatementType statementType,
        IReadOnlyList<LineSpec> specs,
        CancellationToken ct)
    {
        var existingSchema = await db.ReportSchemas
            .Include(s => s.Lines)
            .FirstOrDefaultAsync(s => s.Code == code, ct);

        if (existingSchema is not null)
        {
            var existingPatterns = (await db.AccountMappings
                .Where(m => m.SchemaId == existingSchema.Id && m.TenantId == null)
                .Select(m => m.AccountPattern)
                .ToListAsync(ct))
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            var lineByAop = existingSchema.Lines.ToDictionary(l => l.AopCode, StringComparer.OrdinalIgnoreCase);
            var addedAny = false;

            foreach (var spec in specs)
            {
                if (!lineByAop.TryGetValue(spec.Aop, out var line))
                    continue;

                foreach (var pat in spec.Patterns)
                {
                    if (!existingPatterns.Contains(pat))
                    {
                        db.AccountMappings.Add(new AccountMapping
                        {
                            TenantId = null,
                            SchemaId = existingSchema.Id,
                            SchemaLineId = line.Id,
                            AccountPattern = pat,
                            Status = AccountMappingStatus.Approved,
                            ApprovedAt = DateTimeOffset.UtcNow
                        });
                        existingPatterns.Add(pat);
                        addedAny = true;
                    }
                }
            }

            if (addedAny)
                await db.SaveChangesAsync(ct);

            return;
        }

        var schema = new ReportSchema
        {
            Code = code,
            Name = name,
            Jurisdiction = jurisdiction,
            StatementType = statementType,
            ValidFromYear = 2024,
            Version = 1,
            IsActive = true
        };

        db.ReportSchemas.Add(schema);

        var order = 1;
        foreach (var spec in specs)
        {
            var line = new ReportSchemaLine
            {
                SchemaId = schema.Id,
                AopCode = spec.Aop,
                Label = spec.Label,
                Section = spec.Section,
                IndentLevel = spec.Indent,
                SortOrder = order++,
                LineType = spec.Type,
                SignConvention = spec.Sign,
                FormulaExpression = spec.Formula
            };
            db.ReportSchemaLines.Add(line);

            foreach (var pat in spec.Patterns)
            {
                db.AccountMappings.Add(new AccountMapping
                {
                    TenantId = null, // sistemsko pravilo za entitet
                    SchemaId = schema.Id,
                    SchemaLineId = line.Id,
                    AccountPattern = pat,
                    Status = AccountMappingStatus.Approved,
                    ApprovedAt = DateTimeOffset.UtcNow
                });
            }
        }

        await db.SaveChangesAsync(ct);
    }

    private static Task SeedFbihBalanceSheetAsync(AppDbContext db, CancellationToken ct) =>
        SeedSchemaIfMissingAsync(
            db,
            code: "FBIH_BS_2025",
            name: "Bilans stanja — FBiH (FIA)",
            jurisdiction: Jurisdiction.FBiH,
            statementType: StatementType.BalanceSheet,
            specs:
            [
                // AKTIVA
                new("001", "A. STALNA SREDSTVA", "AKTIVA", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(002..007)", []),
                new("002", "Nematerijalna sredstva i upisani neuplaćeni kapital", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["00*", "01*"]),
                new("003", "Nekretnine, postrojenja i oprema", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["02*"]),
                new("004", "Investicijske nekretnine i biološka sredstva", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["03*", "04*", "05*"]),
                new("005", "Dugoročni finansijski plasmani", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["06*"]),
                new("006", "Dugoročna potraživanja", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["07*", "08*"]),
                new("007", "Odložena porezna sredstva i ostala stalna sredstva", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["09*"]),

                new("008", "B. TEKUĆA SREDSTVA", "AKTIVA", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(009..014)", []),
                new("009", "Zalihe materijala, proizvodnje, robe i sredstva za prodaju", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["10*", "11*", "12*", "13*", "14*", "15*", "16*", "17*", "18*", "19*"]),
                new("010", "Gotovina i gotovinski ekvivalenti", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["20*"]),
                new("011", "Kratkoročna potraživanja od kupaca", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["21*"]),
                new("012", "Ostala kratkoročna potraživanja i PDV potraživanja", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["22*", "27*"]),
                new("013", "Kratkoročni finansijski plasmani", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["23*", "24*", "25*", "26*"]),
                new("014", "Aktivna vremenska razgraničenja", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["28*", "29*"]),

                new("015", "UKUPNA AKTIVA (001 + 008)", "AKTIVA", 0, SchemaLineType.Total, SignConvention.NetDebitMinusCredit, "001+008", []),

                // PASIVA
                new("101", "A. KAPITAL", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "SUM(102..106)", []),
                new("102", "Osnovni kapital i upisani neuplaćeni kapital", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["30*", "31*"]),
                new("103", "Rezerve i revalorizacijske rezerve", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["32*", "33*"]),
                new("104", "Neraspoređena dobit ranijih godina", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["34*"]),
                new("105", "Akumulirani gubitak ranijih godina", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["35*"]),
                new("106", "Tekući neto rezultat perioda (iz Bilansa uspjeha)", "PASIVA", 1, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "@NET_PROFIT", []),

                new("107", "B. DUGOROČNE OBAVEZE I REZERVISANJA", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "108+109", []),
                new("108", "Dugoročna rezervisanja i odložene porezne obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["40*"]),
                new("109", "Dugoročni krediti i ostale dugoročne obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["41*"]),

                new("110", "C. KRATKOROČNE OBAVEZE", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "SUM(111..115)", []),
                new("111", "Kratkoročne finansijske obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["42*"]),
                new("112", "Obaveze prema dobavljačima i primljeni avansi", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["43*"]),
                new("113", "Obaveze po osnovu plata i naknada", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["45*"]),
                new("114", "Obaveze za poreze, doprinose, PDV i ostale obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["44*", "46*", "47*", "48*"]),
                new("115", "Pasivna vremenska razgraničenja", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["49*"]),

                new("116", "UKUPNA PASIVA (101 + 107 + 110)", "PASIVA", 0, SchemaLineType.Total, SignConvention.NetCreditMinusDebit, "101+107+110", [])
            ],
            ct);

    private static Task SeedFbihIncomeStatementAsync(AppDbContext db, CancellationToken ct) =>
        SeedSchemaIfMissingAsync(
            db,
            code: "FBIH_BU_2025",
            name: "Bilans uspjeha — FBiH (FIA)",
            jurisdiction: Jurisdiction.FBiH,
            statementType: StatementType.IncomeStatement,
            specs:
            [
                new("201", "POSLOVNI PRIHODI", "PRIHODI", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "202+203", []),
                new("202", "Prihodi od prodaje robe, proizvoda i usluga", "PRIHODI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["60*", "61*"]),
                new("203", "Ostali poslovni prihodi i prihodi od aktiviranja", "PRIHODI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["62*", "63*", "64*", "65*"]),

                new("204", "POSLOVNI RASHODI", "RASHODI", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(205..210)", []),
                new("205", "Nabavna vrijednost prodate robe", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["50*"]),
                new("206", "Troškovi materijala i energije", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["51*"]),
                new("207", "Troškovi plata i ostalih ličnih primanja", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["52*"]),
                new("208", "Troškovi proizvodnih i neproizvodnih usluga", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["53*"]),
                new("209", "Troškovi amortizacije i rezervisanja", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["54*"]),
                new("210", "Nematerijalni troškovi i ostali poslovni rashodi", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["55*", "58*", "59*"]),

                new("211", "POSLOVNI REZULTAT (EBIT)", "REZULTAT", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "201-204", []),

                new("212", "Finansijski prihodi", "FINANSIJSKI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["66*"]),
                new("213", "Finansijski rashodi", "FINANSIJSKI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["56*"]),
                new("214", "Ostali prihodi i dobici", "OSTALI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["67*", "68*", "69*"]),
                new("215", "Ostali rashodi i gubici", "OSTALI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["57*"]),

                new("216", "REZULTAT PRIJE POREZA (EBT)", "REZULTAT", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "211+212-213+214-215", []),
                new("217", "Porez na dobit perioda", "POREZ", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["72*"]),

                new("218", "NETO DOBITAK PERIODA", "NETO_DOBIT", 0, SchemaLineType.Total, SignConvention.NetCreditMinusDebit, "MAX0(216-217)", []),
                new("219", "NETO GUBITAK PERIODA", "NETO_GUBITAK", 0, SchemaLineType.Total, SignConvention.NetDebitMinusCredit, "MIN0(216-217)", [])
            ],
            ct);

    private static Task SeedRsBalanceSheetAsync(AppDbContext db, CancellationToken ct) =>
        SeedSchemaIfMissingAsync(
            db,
            code: "RS_BS_2025",
            name: "Bilans stanja — Republika Srpska (APIF)",
            jurisdiction: Jurisdiction.RS,
            statementType: StatementType.BalanceSheet,
            specs:
            [
                // AKTIVA (RS kontni okvir: kupci 20*, gotovina 24*)
                new("001", "A. STALNA IMOVINA", "AKTIVA", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(002..006)", []),
                new("002", "Nematerijalna ulaganja i upisani neuplaćeni kapital", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["00*", "01*"]),
                new("003", "Nekretnine, postrojenja, oprema i biološka sredstva", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["02*", "03*"]),
                new("004", "Dugoročni finansijski plasmani", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["04*", "05*"]),
                new("005", "Dugoročna potraživanja", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["06*", "07*", "08*"]),
                new("006", "Odložena poreska sredstva", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["09*"]),

                new("007", "B. TEKUĆA (OBRTNA) IMOVINA", "AKTIVA", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(008..013)", []),
                new("008", "Zalihe materijala, proizvodnje, robe i sredstva za prodaju", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["10*", "11*", "12*", "13*", "14*", "15*", "16*", "17*", "18*", "19*"]),
                new("009", "Potraživanja po osnovu prodaje (kupci)", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["20*"]),
                new("010", "Ostala kratkoročna potraživanja i PDV", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["21*", "22*", "27*"]),
                new("011", "Kratkoročni finansijski plasmani i hartije od vrijednosti", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["23*", "25*", "26*"]),
                new("012", "Gotovina i gotovinski ekvivalenti", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["24*"]),
                new("013", "Aktivna vremenska razgraničenja", "AKTIVA", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["28*", "29*"]),

                new("014", "UKUPNA AKTIVA (001 + 007)", "AKTIVA", 0, SchemaLineType.Total, SignConvention.NetDebitMinusCredit, "001+007", []),

                // PASIVA
                new("101", "A. KAPITAL", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "SUM(102..106)", []),
                new("102", "Osnovni kapital", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["30*", "31*"]),
                new("103", "Rezerve i revalorizacione rezerve", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["32*", "33*"]),
                new("104", "Neraspoređeni dobitak ranijih godina", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["34*"]),
                new("105", "Gubitak ranijih godina", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["35*"]),
                new("106", "Tekući neto rezultat perioda (iz Bilansa uspjeha)", "PASIVA", 1, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "@NET_PROFIT", []),

                new("107", "B. DUGOROČNA REZERVISANJA I OBAVEZE", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "108+109", []),
                new("108", "Dugoročna rezervisanja", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["40*"]),
                new("109", "Dugoročne obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["41*"]),

                new("110", "C. KRATKOROČNE OBAVEZE", "PASIVA", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "SUM(111..115)", []),
                new("111", "Kratkoročne finansijske obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["42*"]),
                new("112", "Obaveze iz poslovanja (dobavljači i avansi)", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["43*"]),
                new("113", "Obaveze za zarade i naknade zarada", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["45*"]),
                new("114", "Obaveze za poreze, PDV i ostale obaveze", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["44*", "46*", "47*", "48*"]),
                new("115", "Pasivna vremenska razgraničenja", "PASIVA", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["49*"]),

                new("116", "UKUPNA PASIVA (101 + 107 + 110)", "PASIVA", 0, SchemaLineType.Total, SignConvention.NetCreditMinusDebit, "101+107+110", [])
            ],
            ct);

    private static Task SeedRsIncomeStatementAsync(AppDbContext db, CancellationToken ct) =>
        SeedSchemaIfMissingAsync(
            db,
            code: "RS_BU_2025",
            name: "Bilans uspjeha — Republika Srpska (APIF)",
            jurisdiction: Jurisdiction.RS,
            statementType: StatementType.IncomeStatement,
            specs:
            [
                new("201", "POSLOVNI PRIHODI", "PRIHODI", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "202+203", []),
                new("202", "Prihodi od prodaje robe, proizvoda i usluga", "PRIHODI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["60*", "61*"]),
                new("203", "Ostali poslovni prihodi", "PRIHODI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["62*", "63*", "64*", "65*"]),

                new("204", "POSLOVNI RASHODI", "RASHODI", 0, SchemaLineType.Subtotal, SignConvention.NetDebitMinusCredit, "SUM(205..210)", []),
                new("205", "Nabavna vrijednost prodate robe", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["50*"]),
                new("206", "Troškovi materijala, goriva i energije", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["51*"]),
                new("207", "Troškovi zarada i ostalih ličnih rashoda", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["52*"]),
                new("208", "Troškovi proizvodnih i neproizvodnih usluga", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["53*"]),
                new("209", "Troškovi amortizacije i rezervisanja", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["54*"]),
                new("210", "Nematerijalni i ostali poslovni rashodi", "RASHODI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["55*", "58*", "59*"]),

                new("211", "POSLOVNI DOBITAK / GUBITAK (EBIT)", "REZULTAT", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "201-204", []),

                new("212", "Finansijski prihodi", "FINANSIJSKI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["66*"]),
                new("213", "Finansijski rashodi", "FINANSIJSKI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["56*"]),
                new("214", "Ostali prihodi", "OSTALI", 1, SchemaLineType.Detail, SignConvention.NetCreditMinusDebit, null, ["67*", "68*", "69*"]),
                new("215", "Ostali rashodi", "OSTALI", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["57*"]),

                new("216", "DOBITAK / GUBITAK PRIJE OPOREZIVANJA", "REZULTAT", 0, SchemaLineType.Subtotal, SignConvention.NetCreditMinusDebit, "211+212-213+214-215", []),
                new("217", "Porez na dobit", "POREZ", 1, SchemaLineType.Detail, SignConvention.NetDebitMinusCredit, null, ["72*"]),

                new("218", "NETO DOBITAK PERIODA", "NETO_DOBIT", 0, SchemaLineType.Total, SignConvention.NetCreditMinusDebit, "MAX0(216-217)", []),
                new("219", "NETO GUBITAK PERIODA", "NETO_GUBITAK", 0, SchemaLineType.Total, SignConvention.NetDebitMinusCredit, "MIN0(216-217)", [])
            ],
            ct);

    private static async Task SeedDefaultImportTemplatesAsync(AppDbContext db, CancellationToken ct)
    {
        if (await db.ImportTemplates.AnyAsync(t => t.TenantId == null, ct))
            return;

        db.ImportTemplates.Add(new ImportTemplate
        {
            TenantId = null,
            Name = "Standardni BH bruto bilans (CSV / XLSX)",
            ErpName = "Opšti ERP",
            SourceType = ImportSourceType.TrialBalance,
            ColumnMappingJson = """{"accountCode":"Konto","accountName":"Naziv konta","openDebit":"Početno stanje D","openCredit":"Početno stanje P","periodDebit":"Promet perioda D","periodCredit":"Promet perioda P","closeDebit":"Zaključni saldo D","closeCredit":"Zaključni saldo P"}""",
            Delimiter = ";",
            HasHeaderRow = true,
            DecimalSeparator = ","
        });
        await db.SaveChangesAsync(ct);
    }
}
