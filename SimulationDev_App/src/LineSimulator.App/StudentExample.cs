using System.IO;

namespace LineSimulator.App;

public static class StudentExample
{
    public const string FittedTitle = "Year 5 ED — fitted ambulance arrivals";
    public static string FittedPath => Path.Combine(AppContext.BaseDirectory, "Samples", "ed-shifts-year-5-fitted-ambulance.model");
    public const string CurrentTitle = "Year 5 ED — current shifts";
    public const string EveningReliefTitle = "Year 5 ED — evening relief shifts";
    public static string CurrentPath => Path.Combine(AppContext.BaseDirectory, "Samples", "ed-shifts-year-5.model");
    public static string EveningReliefPath => Path.Combine(AppContext.BaseDirectory, "Samples", "ed-shifts-year-5-evening-relief.model");
}
