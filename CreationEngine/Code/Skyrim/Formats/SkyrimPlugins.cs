namespace CreationEngine.Formats;

/// <summary>
/// Plugins as written for Skyrim Special Edition.
/// </summary>
public sealed partial class SkyrimPlugins : LoadOrder
{
	readonly Lazy<Dictionary<uint, LightForm>> lights;

	/// <summary>Light forms by form ID.</summary>
	public IReadOnlyDictionary<uint, LightForm> Lights => lights.Value;

	/// <param name="files">Plugins in load order.</param>
	public SkyrimPlugins( IEnumerable<(string Name, Stream Stream)> files ) : base( files, new FormIdScheme() )
	{
		lights = new( () => ReadForms( "LIGH", ( _, fields ) => LightForm.Read( fields ) ) );
	}
}
