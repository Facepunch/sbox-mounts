using System;

namespace EvolutionEngine;

/// <summary>Builds a spawnable entity from one of the game's models and the components in this folder.</summary>
internal sealed class EntityPrefabLoader( EntityDefinition definition ) : ResourceLoader<WarframeMount>
{
	PrefabFile _prefab;

	protected override object Load()
	{
		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", definition.Title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", EntityBuilder.ModelPath( Host, definition.Model ) );
		using ( builder.Scope() )
		{
			// Keep gameplay callbacks dormant while assembling the prefab.
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, definition.Name );
			root.NetworkMode = NetworkMode.Object;
			// Whoever held this last may leave. The host takes over instead of destroying it.
			root.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
			root.Tags.Add( "removable" );
			definition.Build( new EntityBuilder( root, Host, definition ) );
		}
		return _prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab" );
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

/// <summary>The object layouts that entity definitions share.</summary>
internal sealed class EntityBuilder( GameObject root, WarframeMount mount, EntityDefinition definition )
{
	public GameObject Root => root;

	public static string ModelPath( WarframeMount mount, string path ) => $"mount://{mount.Ident}{path}.vmdl";

	public EntityStats Stats( string path ) => new( mount.PackagesBin, path );

	/// <summary>The path to a model, or null if this version of the game lacks it.</summary>
	public string OptionalModel( string path ) => path is not null && mount.ModelHeaders.Contains( path ) ? ModelPath( mount, path ) : null;

	/// <summary>
	/// Something that physics moves. It collides as a box because many of the game's models have only a triangle mesh,
	/// which gives a moving body no volume.
	/// </summary>
	public Model AddLoose()
	{
		var model = AddRenderer( root, definition.Model );
		var box = root.AddComponent<BoxCollider>();
		box.Center = model.Bounds.Center;
		box.Scale = model.Bounds.Size;
		// Crates have so little health that landing would break them.
		root.AddComponent<Rigidbody>().EnableImpactDamage = false;
		return model;
	}

	/// <summary>Something that stays where it is put, with the game's own collision.</summary>
	public Model AddFixed()
	{
		var model = AddRenderer( root, definition.Model );
		AddCollider( root, model ).Static = true;
		return model;
	}

	/// <summary>A part of an entity that moves by itself.</summary>
	public GameObject AddPart( GameObject parent, string name, string path, Vector3 position )
	{
		var part = new GameObject( parent, true, name ) { LocalPosition = position };
		AddCollider( part, AddRenderer( part, path ) );
		return part;
	}

	public PointLight AddLight( Vector3 position, Color color, float radius )
	{
		var light = new GameObject( root, true, "light" ) { LocalPosition = position }.AddComponent<PointLight>();
		light.LightColor = color;
		light.Radius = radius;
		// The lamp around it would block all of its light.
		light.Shadows = false;
		return light;
	}

	Model AddRenderer( GameObject target, string path )
	{
		var model = Model.Load( ModelPath( mount, path ) );
		if ( model is null || model.IsError ) throw new InvalidDataException( $"{definition.Name} needs {path}" );
		target.AddComponent<ModelRenderer>().Model = model;
		return model;
	}

	static ModelCollider AddCollider( GameObject target, Model model )
	{
		var collider = target.AddComponent<ModelCollider>();
		collider.Model = model;
		return collider;
	}
}
