using LineSimulator.App;
using LineSimulator.Model;

string source = args.Single();
var pair = DoeSimanExport.ReadPair(source);
var temp = Directory.CreateTempSubdirectory("siman-translation-");
try
{
    void Verify(string mod, string exp, double interval, string formula, int repeats, double hours, string first)
    {
        string path = Path.Combine(temp.FullName, "edited.mod");
        File.WriteAllText(path, mod);
        File.WriteAllText(Path.ChangeExtension(path, ".exp"), exp);
        var parsed = SimanTranslator.Translate(mod, exp);
        var doc = DoeImport.TryRead(path) ?? throw new Exception("File Open refused the pair.");
        if (ModelFile.Write(doc) != ModelFile.Write(parsed)) throw new Exception("Entry points differ.");
        var create = doc.Elements.Single(e => e.Type == ElementTypes.Create);
        var process = doc.Find(create.To.Single())!;
        var dispose = doc.Find(process.To.Single())!;
        var members = process.Choice("resourceMembers").Split('\n').Select(id => doc.Find(id)!).ToList();
        if (create.Seconds("interval") != interval || create.Choice("firstArrival") != "zero" ||
            process.Choice("resourceMode") != "cyclic" || process["work"].Text != formula ||
            dispose.Type != ElementTypes.Dispose || members[0].Name != first ||
            members.Any(m => m.Number("count") != 1) || doc.Setting("hours") != hours ||
            doc.Setting("repeats") != repeats) throw new Exception(ModelFile.Write(doc));
        Console.WriteLine($"{create.Name} -> {process.Name} -> {dispose.Name}; {interval} s, {formula} s, {repeats} x {hours} h; first member {first}");
    }
    Verify(pair.ModelText, pair.ExperimentText, 60, "TRIANGULAR(30,60,90)", 1, 8, "Jane");
    string mod = pair.ModelText.Replace("MinutesToBaseTime(EXPO(1))", "SecondsToBaseTime(EXPO(90))")
        .Replace("MinutesToBaseTime(Triangular(.5,1,1.5))", "SecondsToBaseTime(Triangular(10,20,45))")
        .Replace("Orders are received", "Receive").Replace("Orders are processed by operators", "Handle")
        .Replace("Orders are Finished", "Ship").Replace("Order Entry Personnel", "Crew")
        .Replace("54$", "916$");
    string exp = pair.ExperimentText.Replace("Orders are received", "Receive").Replace("Orders are processed by operators", "Handle")
        .Replace("Orders are Finished", "Ship").Replace("Order Entry Personnel", "Crew").Replace("Jane", "Quinn")
        .Replace("Quinn,Sam,Pete,Mary,Joe", "Joe,Sam,Pete,Mary,Quinn").Replace("1,,HoursToBaseTime(8)", "3,,MinutesToBaseTime(180)");
    Verify(mod, exp, 90, "TRIANGULAR(10,20,45)", 3, 3, "Joe");

    void Reject(string modText, string expText, string reason)
    {
        try { SimanTranslator.Translate(modText, expText); }
        catch (InvalidDataException e) when (e.Message.Contains(reason, StringComparison.OrdinalIgnoreCase))
        {
            Console.WriteLine("Rejected " + reason);
            return;
        }
        throw new Exception("Failed to reject " + reason);
    }
    Reject(mod.Replace("Receive.NumberOut + 1", "Receive.NumberOut + UserChoice"), exp, "ASSIGN");
    Reject(mod.Replace("EXPO(90)", "UNIF(60,120)"), exp, "CREATE");
    Reject(mod.Replace("MinutesToBaseTime(0.0)", "MinutesToBaseTime(2)"), exp, "first-arrival");
    Reject(mod.Replace(",CYC,", ",POR,"), exp, "SEIZE");
    Reject(mod.Replace(",LAST)", ",FIRST)"), exp, "RELEASE");
    Reject(mod.Replace("NEXT(3$)", "NEXT(9999$)"), exp, "destination");
    Reject(mod.Replace("NEXT(3$)", "NEXT(1$)"), exp, "unreachable");
    Reject(mod, exp.Replace(",FIFO,", ",LIFO,"), "QUEUES");
    Reject(mod, exp.Replace("Capacity(1)", "Capacity(2)"), "capacity");
    Reject(mod, exp.Replace("Picture.Report,0.0,0.0,0.0,0.0,0.0,0.0", "Picture.Report,0.0,0.0,0.0,0.0,0.0"), "ENTITIES");
    Reject(mod, exp.Replace("Joe,Sam,Pete,Mary,Quinn", "Joe,Sam,Pete,Mary,Mary"), "duplicate member");
    Reject(mod, exp + "FAILURES: Breakdown;", "FAILURES");
}
finally { temp.Delete(true); }
