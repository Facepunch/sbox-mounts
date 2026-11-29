using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Builds a scene from what's placed in an interior cell. Games add their lighting, and whatever else they have.
/// </summary>
public abstract class CellLoader( LoadOrder plugins, InteriorCell cell ) : SceneLoader<CreationMount>
{
	protected InteriorCell Cell => cell;

	/// <summary>What's really there, as some references stand in for others.</summary>
	protected virtual Reference Resolve( Reference reference ) => reference;

	/// <summary>Add something that's not just its model. Gives back whether it did.</summary>
	protected abstract bool AddReference( Reference reference );

	/// <summary>What a door sounds like as it opens and closes, or null.</summary>
	protected virtual (SoundEvent Open, SoundEvent Close) FindSounds( Reference reference, NifDoor door ) => default;

	/// <summary>Add what isn't placed in the cell, such as its ambient light.</summary>
	/// <param name="contents">The bounds of everything in the cell.</param>
	protected abstract void AddSurroundings( IReadOnlyList<BBox> contents );

	readonly Dictionary<string, Model> models = [];
	readonly List<BBox> bounds = [];

	protected override void BuildScene()
	{
		models.Clear();
		bounds.Clear();

		var contents = plugins.ReadContents( cell );
		foreach ( var reference in contents.References.Select( Resolve ) )
		{
			if ( AddReference( reference ) )
				continue;
			if ( !plugins.Models.TryGetValue( reference.Base, out var form ) || form.IsMarker || form.Model is null )
				continue;

			if ( form.Kind == FormKind.Door && Host.FindDoor( form.Model ) is { } door )
				AddDoor( reference, form, door );
			else if ( FindModel( form.Model ) is not { } model )
				continue;
			else if ( form.Kind == FormKind.Item && CanSimulate( model ) )
				AddItem( reference, form, model );
			else
				AddFixture( reference, form, model );
		}

		AddSurroundings( bounds );

		foreach ( var placement in FindSpawns( contents ).Distinct() )
		{
			var go = new GameObject( true, "Spawn Point" );
			Place( go, placement );
			go.AddComponent<SpawnPoint>();
		}
	}

	/// <summary>The model for a path, or null if there's none or nothing to it.</summary>
	Model FindModel( string path )
	{
		if ( models.TryGetValue( path, out var model ) )
			return model;

		model = Host.LoadModel( path );
		return models[path] = model is not null && (model.MeshCount > 0 || HasPhysics( model )) ? model : null;
	}

	static bool HasPhysics( Model model ) => model.Physics?.Parts.Count > 0;

	/// <summary>Whether a model was made to be moved around.</summary>
	static bool CanSimulate( Model model ) => model.Physics is { Parts.Count: 1 } physics && physics.Parts[0].Mass > 0 && physics.Parts[0].Meshes.Count == 0;

	/// <summary>Add an object for a reference, which has nothing to it yet.</summary>
	protected GameObject AddObject( Reference reference, string name )
	{
		var go = new GameObject( true, name );
		Place( go, reference.Placement );
		go.WorldScale = reference.Scale;
		return go;
	}

	void AddModel( GameObject go, Model model, bool isStatic )
	{
		if ( model.MeshCount > 0 )
		{
			go.AddComponent<ModelRenderer>().Model = model;
			bounds.Add( model.Bounds.Transform( go.WorldTransform ) );
		}

		if ( HasPhysics( model ) )
		{
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = isStatic;
		}
	}

	void AddFixture( Reference reference, ModelForm form, Model model )
	{
		var go = AddObject( reference, form.EditorId );
		go.IsStatic = true;
		AddModel( go, model, true );
	}

	void AddItem( Reference reference, ModelForm form, Model model )
	{
		var go = AddObject( reference, form.EditorId );
		go.NetworkMode = NetworkMode.Object;

		// Everything was left where it had come to rest.
		var prop = go.AddComponent<Prop>( false );
		prop.StartAsleep = true;
		prop.Model = model;
		prop.Enabled = true;
		bounds.Add( model.Bounds.Transform( go.WorldTransform ) );
	}

	void AddDoor( Reference reference, ModelForm form, NifDoor door )
	{
		var go = AddObject( reference, form.EditorId );
		go.NetworkMode = NetworkMode.Object;

		var component = go.AddComponent<CreationDoor>();
		component.IsOpen = reference.IsOpen;
		(component.OpenTime, component.CloseTime) = (door.OpenTime, door.CloseTime);
		(component.OpenSound, component.CloseSound) = FindSounds( reference, door );

		if ( FindModel( DoorPartLoader.ModelPath( form.Model, -1 ) ) is { } frame )
			AddModel( go, frame, true );

		var parts = new List<GameObject>();
		foreach ( var part in door.Parts )
		{
			var child = new GameObject( part.Parent < 0 ? go : parts[part.Parent], true, "Part" );
			parts.Add( child );

			var mover = child.AddComponent<CreationDoorPart>();
			mover.Opening = part.Opening.Select( ToTransform ).ToList();
			mover.Closing = part.Closing.Select( ToTransform ).ToList();
			mover.Pose( reference.IsOpen, 1 );

			if ( FindModel( DoorPartLoader.ModelPath( form.Model, parts.Count - 1 ) ) is { } model )
				AddModel( child, model, false );
		}
	}

	/// <summary>For what's in the model's space, rather than attached to a bone.</summary>
	Transform ToTransform( NifTransform transform )
	{
		var placed = Host.Units.ToTransform( transform );
		return new Transform( placed.Position, placed.Rotation * Units.Facing.Inverse, transform.Scale );
	}

	protected void Place( GameObject go, Placement placement )
	{
		go.WorldPosition = Host.Units.ToPosition( placement.Position );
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
			.Where( x => plugins.Models.TryGetValue( x.Base, out var form ) && form.EditorId == editorId )
			.Select( x => x.Placement )
			.ToArray();
	}
}
