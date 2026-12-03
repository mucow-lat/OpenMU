// <copyright file="HappyHourConfiguration.cs" company="MUnique">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace MUnique.OpenMU.GameLogic.PlugIns.PeriodicTasks;

using System;

/// <summary>
/// The Happy Hour event configuration.
/// </summary>
public class HappyHourConfiguration : PeriodicTaskConfiguration
{
    /// <summary>
    /// Gets the default configuration.
    /// </summary>
    public static HappyHourConfiguration Default => new()
    {
        TaskDuration = TimeSpan.FromHours(1),
        PreStartMessageDelay = TimeSpan.FromSeconds(0),
        StartMessage = "Happy Hour event has been started!",
        EndMessage = "Happy Hour event has ended!",
        Timetable = GenerateTimeSequence(TimeSpan.FromHours(6), new TimeOnly(0, 5)).ToList(), // Every 6 hours,
        ExperienceMultiplier = 1.5f,
    };

    /// <summary>
    /// Gets or sets the experience multiplier.
    /// </summary>
    [Display(ResourceType = typeof(PlugInResources), Name = nameof(PlugInResources.HappyHourConfiguration_ExperienceMultiplier_Name), Order = 100)]
    public float ExperienceMultiplier { get; set; } = 1.5f;

    /// <summary>
    /// Gets or sets the days of the week on which the times of the timetable start the happy hour,
    /// in the server's time zone. Empty means every day.
    /// </summary>
    [Display(Name = "Start days (empty = every day)", Order = 101)]
    public IList<DayOfWeek> StartDays { get; set; } = new List<DayOfWeek>();

    /// <summary>
    /// Gets or sets the days of the week on which a happy hour lasts <see cref="LongDuration"/>
    /// instead of <see cref="PeriodicTaskConfiguration.TaskDuration"/>, in the server's time zone.
    /// </summary>
    [Display(Name = "Long days", Order = 102)]
    public IList<DayOfWeek> LongDays { get; set; } = new List<DayOfWeek>();

    /// <summary>
    /// Gets or sets how long a happy hour which starts on one of the <see cref="LongDays"/> lasts.
    /// </summary>
    [Display(Name = "Long days duration", Order = 103)]
    public TimeSpan LongDuration { get; set; } = TimeSpan.FromHours(1);

    /// <inheritdoc />
    public override TimeSpan GetTaskDuration(DateTime startUtc, TimeZoneInfo serverTimeZone)
        => this.LongDays is { Count: > 0 } days
           && days.Contains(TimeZoneInfo.ConvertTimeFromUtc(startUtc, serverTimeZone).DayOfWeek)
            ? this.LongDuration
            : base.GetTaskDuration(startUtc, serverTimeZone);

    /// <inheritdoc />
    public override bool IsItTimeToStart(TimeZoneInfo serverTimeZone)
    {
        if (this.StartDays is { Count: > 0 } days
            && !days.Contains(TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, serverTimeZone).DayOfWeek))
        {
            return false;
        }

        return base.IsItTimeToStart(serverTimeZone);
    }

    /// <inheritdoc />
    public override DateTime? GetNextStartUtc(DateTime utcNow, TimeZoneInfo serverTimeZone)
    {
        if (this.StartDays is not { Count: > 0 } days)
        {
            return base.GetNextStartUtc(utcNow, serverTimeZone);
        }

        // The base looks at today and tomorrow; from each day of the coming week, the first start on an allowed day.
        var after = utcNow;
        for (var i = 0; i < 8 * Math.Max(1, this.Timetable.Count) && base.GetNextStartUtc(after, serverTimeZone) is { } start; i++)
        {
            if (days.Contains(TimeZoneInfo.ConvertTimeFromUtc(start, serverTimeZone).DayOfWeek))
            {
                return start;
            }

            after = start;
        }

        return null;
    }
}