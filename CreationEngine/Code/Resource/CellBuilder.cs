using CreationEngine.Formats;

namespace CreationEngine;

/// <summary>
/// Which of the things that are placed in a cell to add.
/// </summary>
[Flags]
public enum CellObjects
{
	/// <summary>What stays as it is, which everyone can have their own of.</summary>
	Fixtures = 1 << 0,

	/// <summary>What has to be the same for everyone, such as doors and items.</summary>
	Shared = 1 << 1,

	All = Fixtures | Shared
}

/// <summary>
/// Adds what's placed in cells to the active scene. Games add whatever else they have.
/// </summary>
public abstract class CellBuilder( CreationMount host, LoadOrder plugins )
{
	// The paths of models that there's nothing to.
	readonly HashSet<string> empty = [];

	protected CreationMount Host => host;

	/// <summary>The bounds of everything that's been added.</summary>
	public List<BBox> Bounds { get; } = [];

	/// <summary>What's really there, as some references stand in for others.</summary>
	public virtual Reference Resolve( Reference reference ) => reference;

	/// <summary>Add something that's not just its model. Gives back whether it's one of those, even if it wasn't added.</summary>
	/// <param name="reference">The resolved reference.</param>
	/// <param name="include">What to add.</param>
	/// <param name="added">The object, or null if there's none.</param>
	protected abstract bool AddSpecial( Reference reference, CellObjects include, out GameObject added );

	/// <summary>Add to a fixture that has a model.</summary>
	protected virtual void FinishFixture( Reference reference, GameObject go, Model model ) { }

	/// <summary>What a door sounds like as it opens and closes, or null.</summary>
	protected virtual (SoundEvent Open, SoundEvent Close) FindSounds( Reference reference, NifDoor door ) => default;

	/// <summary>
	/// Add a reference, if it's something that's wanted.
	/// </summary>
	/// <param name="reference">The resolved reference.</param>
	/// <param name="include">What to add.</param>
	/// <returns>The object, or null if there's none.</returns>
	public GameObject Add( Reference reference, CellObjects include = CellObjects.All )
	{
		if ( AddSpecial( reference, include, out var added ) )
			return added;
		if ( !plugins.Models.TryGetValue( reference.Base, out var form ) || form.IsMarker || form.Model is null )
			return null;

		if ( form.Kind == FormKind.Door && host.FindDoor( form.Model ) is { } door )
			return (include & CellObjects.Shared) != 0 ? AddDoor( reference, form, door ) : null;
		if ( FindModel( host.ModelPathOf( reference.Base ) ) is not { } model )
			return null;
		if ( form.Kind == FormKind.Item && CanSimulate( model ) )
			return (include & CellObjects.Shared) != 0 ? AddItem( reference, form, model ) : null;
		return (include & CellObjects.Fixtures) != 0 ? AddFixture( reference, form, model ) : null;
	}

	/// <summary>The paths of the models that a reference needs, going by its form.</summary>
	public IEnumerable<string> ModelsOf( Reference reference )
	{
		if ( !plugins.Models.TryGetValue( reference.Base, out var form ) || form.IsMarker || form.Model is null )
			return [];
		return form.Kind == FormKind.Door && host.FindDoor( form.Model ) is { } door
			? Enumerable.Range( -1, door.Parts.Count + 1 ).Select( x => DoorPartLoader.ModelPath( form.Model, x ) )
			: [host.ModelPathOf( reference.Base )];
	}

	/// <summary>The model for a path, or null if there's none or nothing to it.</summary>
	Model FindModel( string path )
	{
		if ( empty.Contains( path ) )
			return null;
		if ( host.LoadModel( path ) is { } model && (model.MeshCount > 0 || HasPhysics( model )) )
			return model;

		empty.Add( path );
		return null;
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

	/// <param name="go">The object to add it to.</param>
	/// <param name="model">The model.</param>
	/// <param name="isStatic">Whether it never moves.</param>
	/// <param name="path">The model's path if it can be drawn along with others, or null.</param>
	void AddModel( GameObject go, Model model, bool isStatic, string path = null )
	{
		var loader = path is not null && CreationFixture.AreMerged ? host.FindModelLoader( path ) : null;
		bool isMerged = loader is { SolidCount: > 0 };
		if ( isMerged )
			go.AddComponent<CreationFixture>().SetModel( host, path, model );
		if ( model.MeshCount > 0 && !(isMerged && loader.SolidCount == loader.IndexCounts.Count) )
		{
			var renderer = go.AddComponent<ModelRenderer>();
			renderer.Model = model;
			if ( isMerged )
				renderer.BodyGroups = ModelLoader.WithoutSolid;
		}
		if ( model.MeshCount > 0 )
			Bounds.Add( model.Bounds.Transform( go.WorldTransform ) );

		if ( HasPhysics( model ) )
		{
			var collider = go.AddComponent<ModelCollider>();
			collider.Model = model;
			collider.Static = isStatic;
		}
	}

	GameObject AddFixture( Reference reference, ModelForm form, Model model )
	{
		var go = AddObject( reference, form.EditorId );
		go.IsStatic = true;
		AddModel( go, model, true, host.ModelPathOf( reference.Base ) );
		FinishFixture( reference, go, model );
		return go;
	}

	GameObject AddItem( Reference reference, ModelForm form, Model model )
	{
		var go = AddObject( reference, form.EditorId );
		go.NetworkMode = NetworkMode.Object;

		// Everything was left where it had come to rest.
		var prop = go.AddComponent<Prop>( false );
		prop.StartAsleep = true;
		prop.Model = model;
		prop.Enabled = true;
		Bounds.Add( model.Bounds.Transform( go.WorldTransform ) );
		return go;
	}

	GameObject AddDoor( Reference reference, ModelForm form, NifDoor door )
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
		return go;
	}

	/// <summary>For what's in the model's space, rather than attached to a bone.</summary>
	Transform ToTransform( NifTransform transform )
	{
		var placed = host.Units.ToTransform( transform );
		return new Transform( placed.Position, placed.Rotation * Units.Facing.Inverse, transform.Scale );
	}

	public void Place( GameObject go, Placement placement )
	{
		go.WorldPosition = host.Units.ToPosition( placement.Position );
		go.WorldRotation = Units.ToRotation( placement.Rotation );
	}
}
