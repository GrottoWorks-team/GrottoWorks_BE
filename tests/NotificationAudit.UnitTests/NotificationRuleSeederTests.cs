using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Domain.Notifications;
using NotificationAudit.Infrastructure.Data;
using NotificationAudit.Infrastructure.Notifications;
using Xunit;

namespace NotificationAudit.UnitTests;

public sealed class NotificationRuleSeederTests
{
    private static readonly DateTimeOffset SeededAt = new(2026, 12, 14, 0, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Empty_database_seeds_every_catalog_rule_with_default_settings()
    {
        var missing = NotificationRuleSeeder.CreateMissingRules([], SeededAt);

        missing.ToDictionary(rule => rule.Id, rule => rule.EventType).Should()
            .BeEquivalentTo(NotificationRuleCatalog.All);
        missing.Should().OnlyContain(rule => rule.InAppEnabled && rule.Version == 1 && rule.UpdatedAt == SeededAt);
        missing.Select(rule => rule.EventType).Should().OnlyHaveUniqueItems();
    }

    [Theory]
    [InlineData("task.assignment.created")]
    [InlineData("purchase.request.decided")]
    [InlineData("readiness.area.ready")]
    public void Existing_event_under_a_different_id_keeps_its_identity_settings_and_version(string eventType)
    {
        var legacyId = Guid.Parse("72000000-0000-0000-0000-000000000001");
        var existing = NotificationRule.Create(legacyId, eventType, SeededAt.AddDays(-2));
        existing.Update(false, SeededAt.AddDays(-1));
        var before = Snapshot(existing);

        var missing = NotificationRuleSeeder.CreateMissingRules([existing], SeededAt);

        missing.Should().HaveCount(NotificationRuleCatalog.All.Count - 1);
        missing.Should().NotContain(rule => rule.EventType == eventType);
        var catalogId = NotificationRuleCatalog.All.Single(item => item.Value == eventType).Key;
        missing.Should().NotContain(rule => rule.Id == catalogId);
        Snapshot(existing).Should().Be(before);
    }

    [Theory]
    [InlineData("71000000-0000-0000-0000-000000000011", "resource.purchase-request.decided")]
    [InlineData("71000000-0000-0000-0000-000000000012", "readiness.inspection.completed")]
    public void Existing_catalog_id_with_a_legacy_event_name_is_left_unchanged(string id, string eventType)
    {
        var existing = NotificationRule.Create(Guid.Parse(id), eventType, SeededAt.AddDays(-2));
        existing.Update(false, SeededAt.AddDays(-1));
        var before = Snapshot(existing);

        var missing = NotificationRuleSeeder.CreateMissingRules([existing], SeededAt);

        missing.Should().HaveCount(NotificationRuleCatalog.All.Count - 1);
        missing.Should().NotContain(rule => rule.Id == existing.Id);
        missing.Should().NotContain(rule => rule.EventType == NotificationRuleCatalog.All[existing.Id]);
        Snapshot(existing).Should().Be(before);
    }

    [Fact]
    public void Mixed_database_skips_both_occupied_ids_and_events_and_preserves_unrelated_rules()
    {
        var catalog = NotificationRuleCatalog.All.Take(3).ToArray();
        var occupiedId = NotificationRule.Create(catalog[0].Key, catalog[1].Value, SeededAt.AddDays(-2));
        var occupiedEvent = NotificationRule.Create(Guid.NewGuid(), catalog[2].Value, SeededAt.AddDays(-2));
        var unrelated = NotificationRule.Create(Guid.NewGuid(), "custom.notification", SeededAt.AddDays(-2));
        unrelated.Update(false, SeededAt.AddDays(-1));
        NotificationRule[] existing = [occupiedId, occupiedEvent, unrelated];
        var before = existing.Select(Snapshot).ToArray();

        var missing = NotificationRuleSeeder.CreateMissingRules(existing, SeededAt);

        missing.ToDictionary(rule => rule.Id, rule => rule.EventType).Should().BeEquivalentTo(
            NotificationRuleCatalog.All.Skip(3).ToDictionary(item => item.Key, item => item.Value));
        existing.Select(Snapshot).Should().Equal(before);
        existing.Concat(missing).Select(rule => rule.Id).Should().OnlyHaveUniqueItems();
        existing.Concat(missing).Select(rule => rule.EventType).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Repeated_seeding_with_a_legacy_id_adds_nothing_and_preserves_all_rules()
    {
        var existing = NotificationRule.Create(Guid.NewGuid(), "task.assignment.created", SeededAt.AddDays(-2));
        existing.Update(false, SeededAt.AddDays(-1));
        var rules = new List<NotificationRule> { existing };
        rules.AddRange(NotificationRuleSeeder.CreateMissingRules(rules, SeededAt));
        var before = rules.Select(Snapshot).ToArray();

        var missing = NotificationRuleSeeder.CreateMissingRules(rules, SeededAt.AddDays(1));

        rules.Should().HaveCount(NotificationRuleCatalog.All.Count);
        missing.Should().BeEmpty();
        rules.Select(Snapshot).Should().Equal(before);
    }

    [Fact]
    public async Task Persisted_legacy_rules_survive_seed_planning_and_reseeding_in_new_contexts()
    {
        var options = new DbContextOptionsBuilder<NotificationAuditDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        var legacyEvent = NotificationRule.Create(Guid.NewGuid(), "task.assignment.created", SeededAt.AddDays(-3));
        legacyEvent.Update(false, SeededAt.AddDays(-2));
        legacyEvent.Update(true, SeededAt.AddDays(-1));
        legacyEvent.Update(false, SeededAt.AddHours(-1));
        var legacyName = NotificationRule.Create(Guid.Parse("71000000-0000-0000-0000-000000000011"),
            "resource.purchase-request.decided", SeededAt.AddDays(-3));
        legacyName.Update(false, SeededAt.AddDays(-2));
        var unrelated = NotificationRule.Create(Guid.NewGuid(), "custom.notification", SeededAt.AddDays(-3));
        NotificationRule[] existing = [legacyEvent, legacyName, unrelated];
        var before = existing.Select(Snapshot).ToArray();

        await using (var setup = new NotificationAuditDbContext(options))
        {
            setup.NotificationRules.AddRange(existing);
            await setup.SaveChangesAsync();
        }

        await using (var firstSeed = new NotificationAuditDbContext(options))
        {
            var persisted = await firstSeed.NotificationRules.AsNoTracking().ToListAsync();
            firstSeed.NotificationRules.AddRange(NotificationRuleSeeder.CreateMissingRules(persisted, SeededAt));
            (await firstSeed.SaveChangesAsync()).Should().Be(NotificationRuleCatalog.All.Count - 2);
        }

        await using (var secondSeed = new NotificationAuditDbContext(options))
        {
            var persisted = await secondSeed.NotificationRules.AsNoTracking().ToListAsync();
            var missing = NotificationRuleSeeder.CreateMissingRules(persisted, SeededAt.AddDays(1));
            missing.Should().BeEmpty();
            secondSeed.NotificationRules.AddRange(missing);
            (await secondSeed.SaveChangesAsync()).Should().Be(0);

            persisted.Should().HaveCount(NotificationRuleCatalog.All.Count + 1);
            persisted.Select(rule => rule.Id).Should().OnlyHaveUniqueItems();
            persisted.Select(rule => rule.EventType).Should().OnlyHaveUniqueItems();
            foreach (var original in before)
                Snapshot(persisted.Single(rule => rule.Id == original.Id)).Should().Be(original);

            persisted.Should().NotContain(rule => rule.EventType == "purchase.request.decided");
            persisted.Where(rule => !existing.Any(original => original.Id == rule.Id)).Should()
                .OnlyContain(rule => rule.InAppEnabled && rule.Version == 1 && rule.UpdatedAt == SeededAt);
        }
    }

    [Fact]
    public void Event_type_matching_is_case_sensitive_like_the_unique_varchar_index()
    {
        var existing = NotificationRule.Create(Guid.NewGuid(), "TASK.ASSIGNMENT.CREATED", SeededAt.AddDays(-1));

        var missing = NotificationRuleSeeder.CreateMissingRules([existing], SeededAt);

        missing.Should().HaveCount(NotificationRuleCatalog.All.Count);
        missing.Should().Contain(rule => rule.EventType == "task.assignment.created");
    }

    private static (Guid Id, string EventType, bool InAppEnabled, int Version, DateTimeOffset UpdatedAt)
        Snapshot(NotificationRule rule) => (rule.Id, rule.EventType, rule.InAppEnabled, rule.Version, rule.UpdatedAt);
}
