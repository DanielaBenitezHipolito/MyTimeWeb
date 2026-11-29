using MongoDB.Bson;
using MongoDB.Bson.Serialization.Conventions;
using MongoDB.Driver;
using MyTime.Api.Domain;

namespace MyTime.Api.Data;

public sealed class MongoOptions
{
    public string ConnectionString { get; set; } = "";
    public string Database { get; set; } = "mytime";
}

public sealed class MongoContext
{
    static MongoContext()
    {
        ConventionRegistry.Register("mytime", new ConventionPack
        {
            new CamelCaseElementNameConvention(),
            new IgnoreExtraElementsConvention(true),
            new EnumRepresentationConvention(BsonType.String),
        }, t => t.Namespace == typeof(User).Namespace);
    }

    private readonly IMongoDatabase _db;

    public MongoContext(MongoOptions options)
    {
        _db = new MongoClient(options.ConnectionString).GetDatabase(options.Database);
    }

    public IMongoCollection<User> Users => _db.GetCollection<User>("users");
    public IMongoCollection<TaskItem> Tasks => _db.GetCollection<TaskItem>("tasks");
    public IMongoCollection<CalendarEvent> Events => _db.GetCollection<CalendarEvent>("events");
    public IMongoCollection<Habit> Habits => _db.GetCollection<Habit>("habits");
    public IMongoCollection<HabitCheckin> Checkins => _db.GetCollection<HabitCheckin>("habit_checkins");
    public IMongoCollection<Goal> Goals => _db.GetCollection<Goal>("goals");
    public IMongoCollection<Plan> Plans => _db.GetCollection<Plan>("plans");
    public IMongoCollection<Suggestion> Suggestions => _db.GetCollection<Suggestion>("suggestions");
    public IMongoCollection<SuggestionMetric> Metrics => _db.GetCollection<SuggestionMetric>("suggestion_metrics");

    public Task PingAsync(CancellationToken ct) =>
        _db.RunCommandAsync((Command<BsonDocument>)"{ ping: 1 }", cancellationToken: ct);

    public async Task EnsureIndexesAsync(CancellationToken ct = default)
    {
        await Users.Indexes.CreateOneAsync(new CreateIndexModel<User>(
            Builders<User>.IndexKeys.Ascending(u => u.Email), new CreateIndexOptions { Unique = true }), cancellationToken: ct);
        await Tasks.Indexes.CreateOneAsync(new CreateIndexModel<TaskItem>(
            Builders<TaskItem>.IndexKeys.Ascending(t => t.UserId).Ascending(t => t.Done)), cancellationToken: ct);
        await Events.Indexes.CreateOneAsync(new CreateIndexModel<CalendarEvent>(
            Builders<CalendarEvent>.IndexKeys.Ascending(e => e.UserId).Ascending(e => e.Start)), cancellationToken: ct);
        await Habits.Indexes.CreateOneAsync(new CreateIndexModel<Habit>(
            Builders<Habit>.IndexKeys.Ascending(h => h.UserId)), cancellationToken: ct);
        await Checkins.Indexes.CreateOneAsync(new CreateIndexModel<HabitCheckin>(
            Builders<HabitCheckin>.IndexKeys.Ascending(c => c.UserId).Ascending(c => c.HabitId).Ascending(c => c.Date),
            new CreateIndexOptions { Unique = true }), cancellationToken: ct);
        await Goals.Indexes.CreateOneAsync(new CreateIndexModel<Goal>(
            Builders<Goal>.IndexKeys.Ascending(g => g.UserId)), cancellationToken: ct);
        await Plans.Indexes.CreateOneAsync(new CreateIndexModel<Plan>(
            Builders<Plan>.IndexKeys.Ascending(p => p.UserId).Descending(p => p.CreatedAt)), cancellationToken: ct);
        await Suggestions.Indexes.CreateOneAsync(new CreateIndexModel<Suggestion>(
            Builders<Suggestion>.IndexKeys.Ascending(s => s.UserId).Ascending(s => s.Status)), cancellationToken: ct);
    }
}
