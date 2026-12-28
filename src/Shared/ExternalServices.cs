namespace Fff.Platform.Shared;

public static class ExternalServices
{
    /// <summary>Whether outside services are replaced by in-memory ones. Off unless a setting says so.</summary>
    public static bool UsesFakes(this WebApplicationBuilder builder) => builder.Configuration.GetValue("ExternalServices:Fake", false);

    /// <summary>Options from a section; a missing setting stops the start and is named.</summary>
    public static void AddValidatedOptions<T>(this WebApplicationBuilder builder, string section) where T : class =>
        builder.Services.AddOptions<T>().BindConfiguration(section).ValidateDataAnnotations().ValidateOnStart();
}
