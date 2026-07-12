using RumbleStreamCompanion.Core.Models.RumbleApi;

namespace RumbleStreamCompanion.Core.Interfaces;

/// <summary>
/// Inspects API responses for schema drift — new, missing, or type-changed fields —
/// and emits <see cref="Models.Events.ApiSchemaDriftDetected"/> events when drift is found.
/// </summary>
public interface ISchemaMonitorService
{
    /// <summary>
    /// Inspects the <paramref name="response"/> payload against the known baseline schema.
    /// If drift is detected the implementation is expected to publish an
    /// <see cref="Models.Events.ApiSchemaDriftDetected"/> event via the event pipeline.
    /// </summary>
    void Inspect(RumbleLivestreamResponse response);
}
