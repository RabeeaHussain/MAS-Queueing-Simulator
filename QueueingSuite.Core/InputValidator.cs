
using QueueingSuite.Core.Models;
using QueueingSuite.Core.Simulation;
using static QueueingSuite.Core.Models.Fmt;

namespace QueueingSuite.Core;

/// <summary>
/// Stores validation errors and warnings.
/// Errors prevent the simulation from running, while warnings
/// allow the simulation to continue but alert the user to potential issues.
/// </summary>
public sealed class ValidationResult
{
    public List<string> Errors { get; } = new();
    public List<string> Warnings { get; } = new();

    public bool IsValid => Errors.Count == 0;
}

/// <summary>
/// Validates queueing model inputs before analytical calculations
/// or discrete-event simulation begins.
/// </summary>
public static class InputValidator
{
    // Maximum number of customers allowed in a single simulation.
    public const int MaxCustomers = 2_000_000;
    public const int MinimumGeneratedCustomers = 5;

    /// <summary>
    /// Checks all user inputs and returns readable validation messages.
    /// This method reports errors instead of throwing exceptions.
    /// </summary>
    public static ValidationResult Validate(QueueInputs i)
    {
        var v = new ValidationResult();

        bool kfc = i.Session is not null;

        // -----------------------------------------------------
        // QUEUE DISCIPLINE VALIDATION
        // -----------------------------------------------------

        // Ensure that the selected discipline is supported.
        if (!Enum.IsDefined(typeof(QueueDiscipline), i.Discipline))
        {
            v.Errors.Add("Invalid queue discipline. Select FCFS or Priority.");
        }

        // -----------------------------------------------------
        // MODEL PARAMETER VALIDATION
        // -----------------------------------------------------

        if (!kfc)
        {
            // Empirical distributions obtain their values from data,
            // so their corresponding rates do not need to be entered.
            bool lambdaFromData =
                (i.Model is ModelKind.GG1 or ModelKind.GGc) &&
                i.ArrivalKind == DistributionKind.Empirical;

            bool muFromData =
                (i.Model is ModelKind.MG1 or ModelKind.GG1) &&
                i.ServiceKind == DistributionKind.Empirical;

            if (!lambdaFromData)
                Positive(v, i.Lambda, "Arrival rate λ");

            if (!muFromData)
                Positive(v, i.Mu, "Service rate μ");

            // Multi-server models share the same server-count limit.
            if ((i.Model is ModelKind.MMc or ModelKind.MGc or ModelKind.GGc) &&
                (i.Servers < 1 ||
                 i.Servers > MMcCalculator_MaxServers))
            {
                v.Errors.Add(
                    $"Number of servers c must be a whole number between 1 and {MMcCalculator_MaxServers}."
                );
            }

            // Validate the selected service-time distribution.
            if (i.Model is ModelKind.MG1 or ModelKind.GG1 or ModelKind.MGc or ModelKind.GGc)
            {
                CheckDistribution(
                    v,
                    i.ServiceKind,
                    i.ServiceCv,
                    "Service",
                    i.EmpiricalServices,
                    i.Mu
                );
            }

            // Validate the arrival-time distribution for G/G/1 and G/G/c.
            if (i.Model is ModelKind.GG1 or ModelKind.GGc)
            {
                CheckDistribution(
                    v,
                    i.ArrivalKind,
                    i.ArrivalCv,
                    "Arrival",
                    i.EmpiricalInterArrivals,
                    i.Lambda
                );
            }
        }
        else if (!i.Session!.IsUsable)
        {
            v.Errors.Add(
                $"{i.Session.Name} has fewer than 2 customers, so λ and μ cannot be fitted. Choose another session."
            );
        }

        // -----------------------------------------------------
        // SIMULATION SETTINGS VALIDATION
        // -----------------------------------------------------

        int customers = i.Customers;
        bool customerCountAvailable = customers != 0;
        if (customers == 0 && v.IsValid)
        {
            try
            {
                customers = QueueRunner.ResolveAutomaticCustomerCount(i);
                customerCountAvailable = true;
            }
            catch (ArgumentException ex)
            {
                v.Errors.Add(ex.Message);
            }
        }

        if (customerCountAvailable)
        {
            if (!kfc && customers < MinimumGeneratedCustomers)
            {
                v.Errors.Add($"Number of generated customers must be at least {MinimumGeneratedCustomers}.");
            }
            else if (customers > MaxCustomers)
            {
                v.Errors.Add(
                    $"Number of customers is limited to {MaxCustomers:N0}."
                );
            }
        }

        if (i.Warmup < 0)
        {
            v.Errors.Add("Warm-up customers cannot be negative.");
        }
        else if (customerCountAvailable && customers >= 1 && i.Warmup >= customers)
        {
            v.Errors.Add(
                "Warm-up must be smaller than the number of customers."
            );
        }

        if (i.Replications < 1 || i.Replications > 1000)
        {
            v.Errors.Add("Replications must be between 1 and 1000.");
        }

        if (i.Replications > 1 &&
            customerCountAvailable &&
            (long)i.Replications * customers > 50_000_000)
        {
            v.Errors.Add(
                "Replications × customers is too large (limit 50 million simulated customers per run)."
            );
        }

        // -----------------------------------------------------
        // STABILITY AND DISTRIBUTION WARNINGS
        // -----------------------------------------------------

        // Resolve the model only when no earlier validation errors exist.
        if (v.IsValid)
        {
            try
            {
                var r = QueueRunner.Resolve(i);

                // A utilization of 1 or greater means the system is unstable.
                if (r.Rho >= 1)
                {
                    v.Warnings.Add(
                        $"ρ = {N(r.Rho)} ≥ 1: the system is unstable. " +
                        "Formulas have no steady state; the simulation shows the queue growing without bound."
                    );
                }
                else if (r.Rho > 0.95)
                {
                    v.Warnings.Add(
                        $"ρ = {N(r.Rho)} is very close to 1: simulation estimates converge slowly (use more customers or replications)."
                    );
                }

                // Truncated normal distributions may have a different
                // actual mean from the originally requested mean.
                if (r.Service is TruncatedNormalDistribution tn &&
                    tn.MeanShiftFraction > 0.01)
                {
                    v.Warnings.Add(
                        $"Normal service times are truncated at 0 (CV is large): the actual mean is {N(tn.Mean)}, not {N(tn.Mu)}. Formulas use the actual mean/variance."
                    );
                }

                if (r.Arrival is TruncatedNormalDistribution ta &&
                    ta.MeanShiftFraction > 0.01)
                {
                    v.Warnings.Add(
                        $"Normal inter-arrival times are truncated at 0: the actual mean is {N(ta.Mean)}, not {N(ta.Mu)}."
                    );
                }

                // A very large warm-up period reduces the number
                // of customers available for statistics.
                if (i.Warmup > 0 &&
                    i.Warmup > customers / 2)
                {
                    v.Warnings.Add(
                        "Warm-up discards more than half of the customers."
                    );
                }
            }
            catch (ArgumentException ex)
            {
                v.Errors.Add(ex.Message);
            }
        }

        return v;
    }

    // Maximum number of servers supported by the M/M/c calculator.
    private const int MMcCalculator_MaxServers =
        Analytical.MMcCalculator.MaxServers;

    /// <summary>
    /// Checks whether a rate is a finite positive number.
    /// </summary>
    private static void Positive(
        ValidationResult v,
        double x,
        string name)
    {
        if (double.IsNaN(x))
            v.Errors.Add($"{name} must be a number.");
        else if (!double.IsFinite(x))
            v.Errors.Add($"{name} must be finite.");
        else if (x <= 0)
            v.Errors.Add($"{name} must be greater than 0 (got {N(x)}).");
    }

    /// <summary>
    /// Validates a selected probability distribution and its CV.
    /// Empirical distributions require loaded observation data.
    /// </summary>
    private static void CheckDistribution(
        ValidationResult v,
        DistributionKind kind,
        double cv,
        string who,
        IReadOnlyList<double>? data,
        double rate)
    {
        if (kind == DistributionKind.Empirical)
        {
            if (data is null || data.Count < 2)
            {
                v.Errors.Add(
                    $"{who} distribution 'Empirical' needs the KFC CSV loaded (Data tab)."
                );
            }

            return;
        }

        // Some distributions do not require a coefficient of variation.
        if (!DistributionFactory.UsesCv(kind))
            return;

        if (double.IsNaN(cv) ||
            !double.IsFinite(cv) ||
            cv <= 0)
        {
            v.Errors.Add(
                $"{who} CV must be greater than 0 for the {kind} distribution (use Deterministic for no variability)."
            );

            return;
        }

        // A uniform distribution cannot represent a CV greater
        // than 1 / sqrt(3) without producing negative values.
        if (kind == DistributionKind.Uniform &&
            cv > 1 / Math.Sqrt(3) + 1e-12)
        {
            v.Errors.Add(
                $"{who} Uniform supports CV ≤ {1 / Math.Sqrt(3):0.####} (a larger CV would need negative times)."
            );
        }

        // Erlang distributions support CV values up to 1.
        if (kind == DistributionKind.Erlang &&
            cv > 1 + 1e-12)
        {
            v.Errors.Add(
                $"{who} Erlang supports CV ≤ 1 (CV = 1/√k); use Gamma for CV > 1."
            );
        }
    }
}
