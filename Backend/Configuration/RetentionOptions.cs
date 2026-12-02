namespace Backend.Configuration;

public class RetentionOptions
{
    public const string SectionName = "Retention";

    // How often the worker sweeps for cancellations to archive and archives
    // whose five-year retention has expired. Defaults to once a day.
    public int PollIntervalSeconds { get; set; } = 86400;
}
