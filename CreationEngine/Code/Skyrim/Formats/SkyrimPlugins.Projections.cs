namespace CreationEngine.Formats;

partial class SkyrimPlugins
{
	/// <summary>
	/// What's on top of static forms, by form ID, along with a name that those that have the same share. The materials of
	/// covers have yet to be read.
	/// </summary>
	public Dictionary<uint, (string Name, SkyrimProjection Projection)> ReadProjections()
	{
		var materials = ReadForms( "MATO", ( _, fields ) => fields );
		var projections = new Dictionary<uint, (string, SkyrimProjection)>();
		foreach ( var plugin in Plugins )
		{
			foreach ( var record in TopGroup( plugin, "STAT" ) )
			{
				// Later plugins may take it away.
				projections.Remove( record.FormId );

				var field = plugin.ReadFields( record ).FirstOrDefault( x => x.Type == "DNAM" );
				if ( field.Type is null || field.Data.Length < 8 )
					continue;
				float maxAngle = field.Single();
				uint material = plugin.FormId( field with { Data = field.Data[4..] } );
				if ( materials.TryGetValue( material, out var fields ) && SkyrimProjection.Read( fields, maxAngle ) is { } projection )
					projections[record.FormId] = ($"{material:x8}_{BitConverter.SingleToInt32Bits( maxAngle ):x8}", projection);
			}
		}
		return projections;
	}
}
