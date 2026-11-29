namespace CreationEngine.Formats;

public sealed partial class SkyrimPlugins
{
	// Forms of what each door sounds like as it opens and closes, or zero.
	readonly Dictionary<uint, (uint Open, uint Close)> doorSounds = [];

	// Forms of sounds by editor ID, some of which are known by that of an older kind of record.
	readonly Dictionary<string, uint> soundNames = new( StringComparer.OrdinalIgnoreCase );

	/// <summary>
	/// Read what doors sound like, once everything about weapons has been read.
	/// </summary>
	public void ReadDoors()
	{
		foreach ( var (formId, sound) in sounds )
			soundNames[sound.EditorId] = formId;

		foreach ( var plugin in Plugins )
		{
			uint Form( List<PluginField> fields, string type ) => fields.FirstOrDefault( x => x.Type == type ) is { Type: not null } field ? plugin.FormId( field ) : 0;

			foreach ( var record in TopGroup( plugin, "SOUN" ) )
			{
				var fields = plugin.ReadFields( record );
				if ( FieldString( fields, "EDID" ) is { } name && Form( fields, "SDSC" ) is not 0 and var sound )
					soundNames[name] = sound;
			}

			foreach ( var record in TopGroup( plugin, "DOOR" ) )
			{
				var fields = plugin.ReadFields( record );
				doorSounds[record.FormId] = (Form( fields, "SNAM" ), Form( fields, "ANAM" ));
			}
		}
	}

	/// <summary>
	/// What a door sounds like as it opens and closes, or null. Those that don't say have it in their model.
	/// </summary>
	public (SoundForm Open, SoundForm Close) FindSounds( uint formId, NifDoor door )
	{
		var own = doorSounds.GetValueOrDefault( formId );
		return (Find( own.Open, door.OpenSound ), Find( own.Close, door.CloseSound ));

		SoundForm Find( uint form, string name ) => sounds.GetValueOrDefault( form ) ?? sounds.GetValueOrDefault( soundNames.GetValueOrDefault( name ?? "" ) );
	}
}
