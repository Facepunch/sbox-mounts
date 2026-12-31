using System;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>Builds a spawnable vehicle.</summary>
internal sealed class VehiclePrefabLoader( VehicleDefinition definition, NpcModelLoader modelLoader ) : ResourceLoader<WarframeMount>
{
	PrefabFile _prefab;

	protected override async Task<object> LoadAsync()
	{
		var title = Clean( Host.FindText( definition.NameTag ) ) ?? definition.FallbackTitle;
		// The game's own name does not say what it is, which makes it hard to find in a list.
		if ( definition.Kind is not null && !title.Contains( definition.Kind, StringComparison.OrdinalIgnoreCase ) ) title = $"{definition.Kind} {title}";
		var models = new List<Model>();
		if ( modelLoader is not null ) models.Add( await modelLoader.GetOrCreate() as Model );
		else foreach ( var path in definition.Models ) models.Add( await Model.LoadAsync( EntityBuilder.ModelPath( Host, path ) ) );
		if ( models.Any( x => x is null || x.IsError ) ) throw new InvalidDataException( $"{Path}: could not load the model" );

		var builder = new PrefabBuilder().WithName( Path )
			.WithMetadata( "Title", title )
			.WithMetadata( "Group", Host.Title )
			.WithMetadata( "PreviewModel", modelLoader is null ? EntityBuilder.ModelPath( Host, definition.Models[0] ) : WarframeVehicles.ModelPath( Host, definition ) );
		if ( modelLoader is not null ) builder = builder.WithMetadata( "PreviewSequence", "combat" );
		using ( builder.Scope() )
		{
			// Keep gameplay callbacks dormant while assembling the prefab.
			Game.ActiveScene.Enabled = false;
			var root = new GameObject( true, definition.Name );
			root.NetworkMode = NetworkMode.Object;
			// The driver may leave the game. The host takes over instead of destroying it.
			root.Network.SetOrphanedMode( NetworkOrphaned.ClearOwner );
			root.Tags.Add( "removable" );
			definition.Build( new VehicleBuilder( root, Host, models, modelLoader?.Info, title, definition ) );
		}
		return _prefab = builder.Create() ?? throw new InvalidOperationException( $"{Path}: could not create the prefab" );
	}

	/// <summary>Some names start with a tag for an icon.</summary>
	static string Clean( string text )
	{
		if ( text is null ) return null;
		int end = text.IndexOf( '>' );
		return (text.StartsWith( '<' ) && end > 0 ? text[(end + 1)..] : text).Trim();
	}

	protected override void Shutdown()
	{
		PrefabBuilder.Destroy( _prefab );
		_prefab = null;
		base.Shutdown();
	}
}

/// <summary>What a vehicle bumps into things with.</summary>
/// <param name="Bottom">Where the solid part starts and <paramref name="Top"/> where it ends. An exposed driver sticks out above it, so that enemies can see and hit them.</param>
/// <param name="Height">Up to the top of the driver.</param>
/// <param name="Parked">The size of the box around it while nobody drives it.</param>
internal sealed record VehicleHull( float Radius, float Bottom, float Top, float Height, Vector3 Parked );

/// <summary>The object layout that vehicles share.</summary>
/// <param name="info">Only for a vehicle with animations.</param>
internal sealed class VehicleBuilder( GameObject root, WarframeMount mount, List<Model> models, NpcModelInfo info, string title, VehicleDefinition definition )
{
	public WarframeMount Mount => mount;
	public List<Model> Models => models;
	public NpcModelInfo Info => info;

	/// <param name="seat">Where the driver's feet are.</param>
	/// <param name="eyes">For first person.</param>
	public T Add<T>( VehicleHull shape, float health, float mass, Vector3 seat, Vector3 eyes ) where T : WarframeVehicle, new()
	{
		var vehicle = root.AddComponent<T>();
		vehicle.DisplayName = title;
		vehicle.SoundsPath = definition.Sounds;
		vehicle.EffectsPath = definition.Effects;
		vehicle.TooltipTitle = title;
		vehicle.TooltipIcon = "airline_seat_recline_normal";
		vehicle.SitPose = BaseChair.AnimatorSitPose.Standing;
		vehicle.HullRadius = shape.Radius;
		vehicle.HullHeight = shape.Height;
		vehicle.HasExposedDriver = shape.Top < shape.Height;
		vehicle.MaxHealth = vehicle.Health = health;
		// Looking around has no limits.
		vehicle.YawRange = new Vector2( -1e6f, 1e6f );
		vehicle.PitchRange = new Vector2( -85, 85 );

		vehicle.Visuals = new GameObject( root, true, "visuals" );
		vehicle.SeatPosition = new GameObject( vehicle.Visuals, true, "seat" ) { LocalPosition = seat };
		vehicle.EyePosition = new GameObject( vehicle.Visuals, true, "eyes" ) { LocalPosition = eyes };
		vehicle.Exit = new GameObject( root, true, "exit" ) { LocalPosition = Vector3.Left * (shape.Radius + 24) };
		vehicle.ExitPoints = [vehicle.Exit];

		var hull = root.AddComponent<CapsuleCollider>();
		hull.Radius = shape.Radius;
		hull.Start = Vector3.Up * (shape.Bottom + shape.Radius);
		hull.End = Vector3.Up * Math.Max( shape.Top - shape.Radius, shape.Bottom + shape.Radius + 1 );
		// The driver's speed decides how it moves, not friction.
		hull.Friction = 0;
		var feet = new GameObject( root, true, "feet" ).AddComponent<BoxCollider>();
		feet.Scale = shape.Parked;
		feet.Center = Vector3.Up * feet.Scale.z / 2;
		vehicle.Feet = feet;

		var body = vehicle.Body = root.AddComponent<Rigidbody>();
		body.EnableImpactDamage = false;
		body.MassOverride = mass;
		body.Locking = new PhysicsLock { Pitch = true, Roll = true, Yaw = true };
		return vehicle;
	}

	public SkinnedModelRenderer AddRenderer( GameObject parent, Model model, Vector3 position = default )
	{
		var renderer = new GameObject( parent, true, "model" ) { LocalPosition = position }.AddComponent<SkinnedModelRenderer>();
		renderer.Model = model;
		renderer.UseAnimGraph = false;
		return renderer;
	}
}
