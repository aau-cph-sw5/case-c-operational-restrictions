namespace Backend.Configuration;

public class CancellationReminderOptions
{
    public const string SectionName = "CancellationReminder";

    public int ReminderIntervalMinutes { get; set; } = 60;

    public int PollIntervalSeconds { get; set; } = 30;
}

