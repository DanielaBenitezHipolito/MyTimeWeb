using MongoDB.Bson;
using MongoDB.Bson.Serialization.Attributes;

namespace MyTime.Api.Domain;

public enum EventKind { Event, Block }
public enum SuggestionStatus { Pending, Accepted, Edited, Discarded, Superseded }
public enum Quadrant { UrgentImportant, Important, Urgent, Neither }
public enum AiSource { Ai, Rules }

public abstract class Doc
{
    [BsonId, BsonRepresentation(BsonType.ObjectId)]
    public string Id { get; set; } = ObjectId.GenerateNewId().ToString();
}

public sealed class User : Doc
{
    public string Email { get; set; } = "";
    public string Name { get; set; } = "";
    public string PasswordHash { get; set; } = "";
    public string TimeZone { get; set; } = "America/Bogota";
    public string WorkdayStart { get; set; } = "08:00";
    public string WorkdayEnd { get; set; } = "20:00";
    /// <summary>Días en los que se pueden proponer bloques. 0 = domingo ... 6 = sábado.</summary>
    public int[] WorkDays { get; set; } = [0, 1, 2, 3, 4, 5, 6];
    public int FocusMinutes { get; set; } = 25;
    public int BreakMinutes { get; set; } = 5;
    public DateTime PrivacyAcceptedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class TaskItem : Doc
{
    public string UserId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Notes { get; set; }
    public DateTime? DueAt { get; set; }
    public int EstimatedMinutes { get; set; } = 60;
    public bool Important { get; set; }
    public string? GoalId { get; set; }
    /// <summary>Materia, proyecto o área a la que pertenece la tarea.</summary>
    public string? Category { get; set; }
    /// <summary>Desde cuándo se puede trabajar en la tarea (por ejemplo, cuando abre una actividad).</summary>
    public DateTime? AvailableAt { get; set; }
    public bool Done { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class CalendarEvent : Doc
{
    public string UserId { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public EventKind Kind { get; set; } = EventKind.Event;
    public string? TaskId { get; set; }
}

public sealed class Habit : Doc
{
    public string UserId { get; set; } = "";
    public string Title { get; set; } = "";
    /// <summary>0 = domingo ... 6 = sábado.</summary>
    public int[] DaysOfWeek { get; set; } = [];
    public string StartTime { get; set; } = "07:00";
    public int DurationMinutes { get; set; } = 30;
    public bool Active { get; set; } = true;
    /// <summary>
    /// true: hábito que se marca a diario y lleva racha. false: compromiso fijo de la rutina
    /// (trabajo, clases, sueño) que solo reserva el tiempo.
    /// </summary>
    public bool Tracked { get; set; } = true;
    public DateTime CreatedAt { get; set; }
}

public sealed class HabitCheckin : Doc
{
    public string UserId { get; set; } = "";
    public string HabitId { get; set; } = "";
    /// <summary>Fecha local del usuario, yyyy-MM-dd.</summary>
    public string Date { get; set; } = "";
}

public sealed class Goal : Doc
{
    public string UserId { get; set; } = "";
    public string Title { get; set; } = "";
    public string? Description { get; set; }
    /// <summary>yyyy-MM-dd</summary>
    public string? TargetDate { get; set; }
    public DateTime CreatedAt { get; set; }
}

public sealed class Plan : Doc
{
    public string UserId { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public string Summary { get; set; } = "";
    public AiSource SummarySource { get; set; }
    public List<UnscheduledTask> Unscheduled { get; set; } = [];
}

public sealed class UnscheduledTask
{
    public string TaskId { get; set; } = "";
    public string Title { get; set; } = "";
    public int RemainingMinutes { get; set; }
}

public sealed class Suggestion : Doc
{
    public string UserId { get; set; } = "";
    public string PlanId { get; set; } = "";
    public string TaskId { get; set; } = "";
    public string TaskTitle { get; set; } = "";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public Quadrant Quadrant { get; set; }
    public bool AtRisk { get; set; }
    public SuggestionStatus Status { get; set; } = SuggestionStatus.Pending;
    public AiSource SummarySource { get; set; }
}

/// <summary>
/// Métrica anónima de utilidad de las sugerencias: no guarda identificador de
/// usuario ni contenido, conforme a lo definido en el plan de trabajo (Ley 1581 de 2012).
/// </summary>
public sealed class SuggestionMetric : Doc
{
    public SuggestionStatus Action { get; set; }
    public AiSource Source { get; set; }
    public string Day { get; set; } = "";
}
