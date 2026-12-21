using Sandbox;
using Sandbox.Animation;
using System.Linq;

namespace UnrealEngine2.Postal2.Weapons;

internal sealed class CatProjectilePrefab( string model, string graph, string[] skins, float radius, float height, float speed, float mass, Vector3 acceleration,
	float lifetime, float fuse, string launchSound, string introSample, string flightSound, string bounceSound, string trail, string impactEffect, SplatSetup splat )
	: Base.WorldModelPrefab( model, null, skinned: true )
{
	internal const string SilencerPath = "entities/projectiles/Inventory/CatRocket.prefab";

	internal int MaxBounces { get; set; } = 20;
	internal float? MaxSpeed { get; set; }

	protected override void Configure( GameObject root, ModelRenderer renderer )
	{
		root.NetworkMode = NetworkMode.Object;
		root.Tags.Add( "projectile" );
		var visual = (SkinnedModelRenderer)renderer;
		visual.UseAnimGraph = true;
		visual.Animation.Graph = Graph.Load( $"mount://{Host.Ident}/{graph}" );
		visual.CreateBoneObjects = true;
		var pelvis = visual.GetBoneObject( "Bip01 Pelvis" );
		var drips = GameObject.GetPrefab( $"mount://{Host.Ident}/{trail}" ).Clone( Transform.Zero, pelvis );
		drips.NetworkMode = NetworkMode.Snapshot;
		var collider = root.AddComponent<BoxCollider>();
		collider.Scale = new Vector3( radius, radius, height ) * (2 * Units.InchesPerUnit);
		var body = root.AddComponent<Rigidbody>();
		body.MassOverride = mass;
		body.Gravity = false;
		body.LinearDamping = 0;
		body.EnhancedCcd = true;
		body.EnableImpactDamage = false;
		var cat = root.AddComponent<CatProjectile>();
		var launch = cat.Voice = root.AddComponent<SoundPointComponent>();
		cat.NoticeRange = ((GameMount)Host).CatImpactNoticeRange;
		cat.IntroDuration = Host.ReadSampleDuration( introSample );
		cat.FlightSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{flightSound}" );
		launch.SoundEvent = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{launchSound}" );
		launch.SoundOverride = true;
		launch.DistanceAttenuationOverride = true;
		launch.DistanceAttenuation = true;
		launch.Distance = 100 * Units.InchesPerUnit;
		cat.BounceSound = GameResource.Load<SoundEvent>( $"mount://{Host.Ident}/{bounceSound}" );
		cat.Splat = splat.Load( Host.Ident );
		cat.ImpactEffect = GameObject.GetPrefab( $"mount://{Host.Ident}/{impactEffect}" );
		cat.Lifetime = lifetime;
		cat.Fuse = fuse;
		cat.Speed = speed * Units.InchesPerUnit;
		cat.MaxSpeed = (MaxSpeed ?? speed) * Units.InchesPerUnit;
		cat.MaxBounces = MaxBounces;
		cat.Acceleration = acceleration * Units.InchesPerUnit;
		cat.Skins = skins?.Select( path => Material.Load( $"mount://{Host.Ident}/{path}" ) ).ToArray();
		if ( fuse > 0 ) cat.GrenadeExplosion = GameObject.GetPrefab( $"mount://{Host.Ident}/effects/FX/GrenadeExplosion.prefab" );
	}
}
