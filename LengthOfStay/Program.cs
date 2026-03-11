using LengthOfStayPredictor.Services;

const string dataFile = "historical_data.csv";
const int facilityBeds = 200;
const int currentOccupancy = 185;

// ── Step 1: Generate mock historical data ──
Console.WriteLine("Generating mock historical dataset...");
MockDataGenerator.GenerateCsv(dataFile, recordCount: 20000);
Console.WriteLine($"Generated {dataFile} with 20,000 records.\n");

// ── Step 2: Train the regression model ──
var modelService = new LosModelService();
modelService.TrainModel(dataFile);

// ── Step 3: Generate a mock waitlist & predict LOS for each person ──
var waitlist = MockDataGenerator.GenerateMockWaitlist(count: 250);
modelService.PredictWaitlist(waitlist, facilityBeds);

// Print a sample of predictions
Console.WriteLine("Sample waitlist predictions (first 10):");
Console.WriteLine("┌────────┬──────────────────────────────┬─────────────────────┐");
Console.WriteLine("│   ID   │ Diagnosis                    │ Predicted LOS (days)│");
Console.WriteLine("├────────┼──────────────────────────────┼─────────────────────┤");
foreach (var person in waitlist.Take(10))
{
    Console.WriteLine($"│ {person.Id,6} │ {person.Diagnosis,-28} │ {person.PredictedLengthOfStayDays,19:F0} │");
}
Console.WriteLine("└────────┴──────────────────────────────┴─────────────────────┘");
Console.WriteLine();

// ── Step 4: Simulate waitlist velocity ──
LosModelService.SimulateWaitlistVelocity(waitlist, facilityBeds, currentOccupancy, monthsToSimulate: 36);