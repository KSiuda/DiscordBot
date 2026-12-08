namespace OazaBot.Infrastructure;

public static class GuildEnrollmentCommandRules
{
    public static CommandAudience Audience(bool enabled, string name, FeaturePolicy policy, ServerIntegrations integrations, Func<IntegrationSlot, ulong, bool>? mapped = null)
        => enabled ? FeatureDependencies.Audience(name, policy, integrations, mapped) :
            name is "prywatnosc" or "moje-dane" ? CommandAudience.Members : CommandAudience.Hidden;
}
