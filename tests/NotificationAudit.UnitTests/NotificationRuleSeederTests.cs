using FluentAssertions;
using NotificationAudit.Application.Notifications;
using NotificationAudit.Domain.Notifications;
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

    [Fact]
    public void Existing_event_under_a_different_id_keeps_its_identity_settings_and_version()
    {
        const string eventType = "task.assignment.created";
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

    [Fact]
    public void Existing_catalog_id_with_a_legacy_event_name_is_left_unchanged()
    {
        const string id = "71000000-0000-0000-0000-000000000011";
        const string eventType = "resource.purchase-request.decided";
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

    private static (Guid Id, string EventType, bool InAppEnabled, int Version, DateTimeOffset UpdatedAt)
        Snapshot(NotificationRule rule) => (rule.Id, rule.EventType, rule.InAppEnabled, rule.Version, rule.UpdatedAt);
}
