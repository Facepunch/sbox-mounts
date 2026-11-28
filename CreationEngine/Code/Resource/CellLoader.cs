using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a scene from the statics placed in an interior cell.
/// </summary>
public sealed class CellLoader( LoadOrder plugins, InteriorCell cell ) : SceneLoader<CreationMount>
{
	protected override void BuildScene()
	{
		var contents = plugins.ReadContents( cell );
		var models = new Dictionary<string, Model>();

		foreach ( var reference in contents.References )
		{
			if ( !plugins.Statics.TryGetValue( reference.Base, out var form ) || form.IsMarker || form.Model is null )
				continue;
			if ( !models.TryGetValue( form.Model, out var model ) )
				models[form.Model] = model = Host.LoadModel( form.Model );
			if ( model is null )
				continue;

			var go = new GameObject( true, form.EditorId ) { IsStatic = true };
			Place( go, reference.Placement );
			go.WorldScale = reference.Scale;
			go.AddComponent<ModelRenderer>().Model = model;

			if ( model.Physics?.Parts.Count > 0 )
			{
				var collider = go.AddComponent<ModelCollider>();
				collider.Model = model;
				collider.Static = true;
			}
		}

		// Something to see by, until the cell's own lighting is supported.
		new GameObject( true, "Ambient" ).AddComponent<AmbientLight>().Color = Color.White;

		foreach ( var placement in FindSpawns( contents ).Distinct() )
		{
			var go = new GameObject( true, "Spawn Point" );
			Place( go, placement );
			go.AddComponent<SpawnPoint>();
		}
	}

	static void Place( GameObject go, Placement placement )
	{
		go.WorldPosition = Units.ToPosition( placement.Position );
		go.WorldRotation = Units.ToRotation( placement.Rotation );
	}

	/// <summary>
	/// Where the console would put the player, or else where the doors into the cell do.
	/// </summary>
	IEnumerable<Placement> FindSpawns( CellContents contents )
	{
		var markers = Markers( "COCMarkerHeading" );
		if ( markers.Length > 0 )
			return markers;

		var arrivals = contents.Doors.Where( plugins.Arrivals.ContainsKey ).Select( x => plugins.Arrivals[x] ).ToArray();
		return arrivals.Length > 0 ? arrivals : Markers( "XMarkerHeading" );

		Placement[] Markers( string editorId ) => contents.References
			.Where( x => plugins.Statics.TryGetValue( x.Base, out var form ) && form.EditorId == editorId )
			.Select( x => x.Placement )
			.ToArray();
	}
}
