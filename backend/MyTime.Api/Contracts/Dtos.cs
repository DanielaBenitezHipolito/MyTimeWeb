using MyTime.Api.Domain;

namespace MyTime.Api.Contracts;

public record RegisterRequest(string Name, string Email, string Password, string? TimeZone, bool AcceptPrivacy);
public record LoginRequest(string Email, string Password);
public record UserDto(string Id, string Name, string Email, string TimeZone, string WorkdayStart, string WorkdayEnd, int[] WorkDays, int FocusMinutes, int BreakMinutes);
public record AuthResponse(string Token, UserDto User);
public record SettingsRequest(string Name, string TimeZone, string WorkdayStart, string WorkdayEnd, int[]? WorkDays = null, int? FocusMinutes = null, int? BreakMinutes = null);

public record TaskInput(string Title, string? Notes, DateTimeOffset? DueAt, int EstimatedMinutes, bool Important, string? GoalId, bool Done = false, string? Category = null, DateTimeOffset? AvailableAt = null);
public record TaskDto(string Id, string Title, string? Notes, DateTime? DueAt, int EstimatedMinutes, bool Important, string? GoalId, bool Done, Quadrant Quadrant, string? Category, DateTime? AvailableAt);

public record EventInput(string Title, DateTimeOffset Start, DateTimeOffset End);
public record CalendarItemDto(string Id, string Title, DateTime Start, DateTime End, string Kind, string? TaskId);

public record HabitInput(string Title, int[] DaysOfWeek, string StartTime, int DurationMinutes, bool Active = true, bool Tracked = true);
public record HabitDto(string Id, string Title, int[] DaysOfWeek, string StartTime, int DurationMinutes, bool Active, int Streak, bool ScheduledToday, bool DoneToday, string Today, List<string> RecentCheckins, bool Tracked);

public record GoalInput(string Title, string? Description, string? TargetDate);
public record GoalDto(string Id, string Title, string? Description, string? TargetDate, int TotalTasks, int DoneTasks, int Progress);

public record CaptureRequest(string Text);
public record CaptureDraft(string Kind, string Title, DateTime? DueAt, DateTime? StartAt, int Minutes, bool Important, string? Category, DateTime? AvailableAt);
public record CaptureResponse(AiSource Source, List<CaptureDraft> Drafts);
public record ConfirmDraft(string Kind, string Title, DateTimeOffset? DueAt, DateTimeOffset? StartAt, int Minutes, bool Important, string? Category = null, DateTimeOffset? AvailableAt = null);
public record ConfirmRequest(List<ConfirmDraft> Drafts);
public record ConfirmResponse(int Tasks, int Events);

public record GeneratePlanRequest(int Days, string? StartDate = null);
public record SuggestionDto(string Id, string TaskId, string TaskTitle, DateTime Start, DateTime End, Quadrant Quadrant, bool AtRisk);
public record UnscheduledDto(string TaskId, string Title, int RemainingMinutes);
public record PlanDto(string? Id, DateTime? CreatedAt, string Summary, AiSource? SummarySource, List<SuggestionDto> Suggestions, List<UnscheduledDto> Unscheduled);
public record AcceptRequest(DateTimeOffset? Start, DateTimeOffset? End);
public record MetricCount(SuggestionStatus Action, AiSource Source, int Count);
