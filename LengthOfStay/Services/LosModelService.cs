using LengthOfStayPredictor.Models;
using Microsoft.ML;
using System.Data;
using System.Globalization;

namespace LengthOfStayPredictor.Services;

/// <summary>
/// Trains a regression model to predict Length of Stay (days)
/// and provides prediction + waitlist simulation capabilities.
/// </summary>
public class LosModelService
{
    private readonly MLContext _mlContext;
    private ITransformer? _model;
    private PredictionEngine<ModelInput, LengthOfStayPrediction>? _predictionEngine;

    public LosModelService()
    {
        _mlContext = new MLContext(seed: 42);
    }

    /// <summary>
    /// Loads historical CSV, transforms raw records into features, trains the model,
    /// and prints evaluation metrics.
    /// </summary>
    public void TrainModel(string csvPath)
    {
        Console.WriteLine("Loading training data...");

        // Load raw CSV
        IDataView rawData = _mlContext.Data.LoadFromTextFile<PatientRecord>(
            csvPath, hasHeader: true, separatorChar: ',');

        // Transform raw records → ModelInput (compute age, LOS)
        var records = _mlContext.Data.CreateEnumerable<PatientRecord>(rawData, reuseRowObject: false);
        var inputs = records.Select(ToModelInput).Where(m => m.LengthOfStayDays > 0).ToList();

        IDataView trainingData = _mlContext.Data.LoadFromEnumerable(inputs);

        // Train/test split
        var split = _mlContext.Data.TrainTestSplit(trainingData, testFraction: 0.2);

        Console.WriteLine($"Training set: {split.TrainSet.GetRowCount()} records");
        Console.WriteLine($"Test set:     {split.TestSet.GetRowCount()} records");

        // Build pipeline
        var pipeline = _mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "DiagnosisEncoded", inputColumnName: nameof(ModelInput.Diagnosis))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "ReferralDiagEncoded", inputColumnName: nameof(ModelInput.ReferralDiagnosis)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "LegalStatusEncoded", inputColumnName: nameof(ModelInput.LegalStatus)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "BarriersEncoded", inputColumnName: nameof(ModelInput.Barriers)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "ChargesEncoded", inputColumnName: nameof(ModelInput.Charges)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "ReligionEncoded", inputColumnName: nameof(ModelInput.Religion)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "EthnicityEncoded", inputColumnName: nameof(ModelInput.Ethnicity)))
            .Append(_mlContext.Transforms.Categorical.OneHotEncoding(
                outputColumnName: "CountyEncoded", inputColumnName: nameof(ModelInput.County)))
            .Append(_mlContext.Transforms.Concatenate("Features",
                nameof(ModelInput.AgeAtAdmission),
                nameof(ModelInput.Sex),
                nameof(ModelInput.FacilityBeds),
                nameof(ModelInput.Education),
                nameof(ModelInput.MaritalStatus),
                nameof(ModelInput.VeteranStatus),
                "DiagnosisEncoded",
                "ReferralDiagEncoded",
                "LegalStatusEncoded",
                "BarriersEncoded",
                "ChargesEncoded",
                "ReligionEncoded",
                "EthnicityEncoded",
                "CountyEncoded"))
            .Append(_mlContext.Transforms.NormalizeMinMax("Features"))
            .Append(_mlContext.Regression.Trainers.FastTree(
                labelColumnName: "Label",
                featureColumnName: "Features",
                numberOfLeaves: 20,
                numberOfTrees: 200,
                minimumExampleCountPerLeaf: 10,
                learningRate: 0.1));

        Console.WriteLine("Training model...");
        _model = pipeline.Fit(split.TrainSet);

        // Evaluate
        var predictions = _model.Transform(split.TestSet);
        var metrics = _mlContext.Regression.Evaluate(predictions, labelColumnName: "Label");

        Console.WriteLine();
        Console.WriteLine("╔══════════════════════════════════════╗");
        Console.WriteLine("║        MODEL EVALUATION METRICS      ║");
        Console.WriteLine("╠══════════════════════════════════════╣");
        Console.WriteLine($"║  R² Score:          {metrics.RSquared,14:F4}  ║");
        Console.WriteLine($"║  MAE (days):        {metrics.MeanAbsoluteError,14:F2}  ║");
        Console.WriteLine($"║  RMSE (days):       {metrics.RootMeanSquaredError,14:F2}  ║");
        Console.WriteLine("╚══════════════════════════════════════╝");
        Console.WriteLine();

        _predictionEngine = _mlContext.Model.CreatePredictionEngine<ModelInput, LengthOfStayPrediction>(_model);
    }

    /// <summary>
    /// Predicts the length of stay for each person on the waitlist.
    /// </summary>
    public void PredictWaitlist(List<WaitlistPerson> waitlist, int facilityBeds)
    {
        if (_predictionEngine is null)
            throw new InvalidOperationException("Model must be trained before making predictions.");

        foreach (var person in waitlist)
        {
            var input = new ModelInput
            {
                AgeAtAdmission = (float)(DateTime.Today - person.DateOfBirth).TotalDays / 365.25f,
                Diagnosis = person.Diagnosis,
                ReferralDiagnosis = person.ReferralDiagnosis,
                LegalStatus = person.LegalStatus,
                Sex = person.Sex,
                FacilityBeds = facilityBeds,
                Barriers = person.Barriers,
                Charges = person.Charges,
                Religion = person.Religion,
                Education = person.Education,
                Ethnicity = person.Ethnicity,
                MaritalStatus = person.MaritalStatus,
                County = person.County,
                VeteranStatus = person.VeteranStatus
            };

            var prediction = _predictionEngine.Predict(input);
            person.PredictedLengthOfStayDays = Math.Max(prediction.PredictedLengthOfStayDays, 14); // floor at 14 days
        }
    }

    /// <summary>
    /// Simulates the waitlist month-by-month given a bed capacity and
    /// the predicted LOS for each person.
    /// </summary>
    public static void SimulateWaitlistVelocity(
        List<WaitlistPerson> waitlist,
        int totalBeds,
        int currentOccupancy,
        int monthsToSimulate = 36)
    {
        Console.WriteLine("╔══════════════════════════════════════════════════════════════════╗");
        Console.WriteLine("║                WAITLIST VELOCITY SIMULATION                      ║");
        Console.WriteLine("╠══════════════════════════════════════════════════════════════════╣");
        Console.WriteLine($"║  Total beds: {totalBeds}    Current occupancy: {currentOccupancy}    Waitlist: {waitlist.Count,-5} ║");
        Console.WriteLine("╠══════════════════════════════════════════════════════════════════╣");
        Console.WriteLine("║  Month        | Admitted | Discharged | Occupancy | Waitlist     ║");
        Console.WriteLine("╠══════════════════════════════════════════════════════════════════╣");

        // Track in-facility patients as (days remaining)
        var inFacility = new List<float>();

        // Seed current occupancy with average predicted LOS (rough approximation)
        float avgLos = waitlist.Count > 0
            ? waitlist.Average(w => w.PredictedLengthOfStayDays)
            : 180;

        var rng = new Random(7);
        for (int i = 0; i < currentOccupancy; i++)
            inFacility.Add(rng.Next(1, (int)avgLos));

        var waitQueue = new Queue<WaitlistPerson>(waitlist);
        var startDate = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        for (int month = 0; month < monthsToSimulate; month++)
        {
            var currentMonth = startDate.AddMonths(month);
            int daysInMonth = DateTime.DaysInMonth(currentMonth.Year, currentMonth.Month);

            // Discharge patients whose time is up
            int discharged = inFacility.RemoveAll(d => d <= daysInMonth);

            // Decrement remaining days for continuing patients
            for (int i = 0; i < inFacility.Count; i++)
                inFacility[i] -= daysInMonth;

            // Admit from waitlist to fill open beds
            int openBeds = totalBeds - inFacility.Count;
            int admitted = 0;
            while (openBeds > 0 && waitQueue.Count > 0)
            {
                var person = waitQueue.Dequeue();
                inFacility.Add(person.PredictedLengthOfStayDays);
                openBeds--;
                admitted++;
            }

            Console.WriteLine($"║  {currentMonth:MMM yyyy}      |    {admitted,3}   |     {discharged,3}    |    {inFacility.Count,3}    |    {waitQueue.Count,4}     ║");

            if (waitQueue.Count == 0 && month > 0)
            {
                Console.WriteLine("║                                                                  ║");
                Console.WriteLine($"║  ✓ Waitlist cleared in {month + 1} months ({currentMonth:MMM yyyy})                        ║");
                break;
            }
        }

        Console.WriteLine("╚══════════════════════════════════════════════════════════════════╝");
    }

    /// <summary>Converts a raw CSV record to a feature-engineered ModelInput.</summary>
    private static ModelInput ToModelInput(PatientRecord record)
    {
        var dob = DateTime.ParseExact(record.DateOfBirth!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var admission = DateTime.ParseExact(record.DateOfAdmission!, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var discharge = DateTime.ParseExact(record.DateOfDischarge!, "yyyy-MM-dd", CultureInfo.InvariantCulture);

        return new ModelInput
        {
            LengthOfStayDays = (float)(discharge - admission).TotalDays,
            AgeAtAdmission = (float)(admission - dob).TotalDays / 365.25f,
            Diagnosis = record.Diagnosis,
            ReferralDiagnosis = record.ReferralDiagnosis,
            LegalStatus = record.LegalStatus,
            Sex = record.Sex,
            FacilityBeds = record.FacilityBeds,
            Barriers = record.Barriers,
            Charges = record.Charges,
            Religion = record.Religion,
            Education = record.Education,
            Ethnicity = record.Ethnicity,
            MaritalStatus = record.MaritalStatus,
            County = record.County,
            VeteranStatus = record.VeteranStatus
        };
    }
}