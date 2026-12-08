using Sandbox;
using UnrealEngine2.Postal2.Weapons;

namespace UnrealEngine2.Postal2.Npcs;

public sealed class PawnBlood : Component
{
	internal const string AssetPath = "effects/pawn_blood.prefab";
	[Property] public GameObject Hit { get; set; }
	[Property] public GameObject Head { get; set; }
	[Property] public ProjectileSplat Wall { get; set; }
	[Property] public ProjectileSplat BodyImpact { get; set; }
	[Property] public ProjectileSplat Floor { get; set; }
	[Property] public PuddleFeeder Feeder { get; set; }
	[Property] public GameObject Splash { get; set; }
	[Property] public SoundEvent StreamSound { get; set; }
	[Property] public int StreamSamples { get; set; }
	[Property] public float StreamInterval { get; set; }
	[Property] public float StreamVariance { get; set; }
	[Property] public PuddleFeeder StreamPool { get; set; }
	[Property] public string Popped { get; set; }
	[Property] public float PoppedRatio { get; set; }
	[Property] public string LimbDrips { get; set; }
	[Property] public string LimbBurst { get; set; }
	[Property] public string Drips { get; set; }
	[Property] public float Delay { get; set; }
	[Property] public float Duration { get; set; }
	TimeSince age;

	internal static bool MakesBlood( DamageInfo hit ) => hit.Tags.HasAny( "bullet", "buckshot", "slash", "blunt", "smash", "kick" );

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Impact( string path, GameObject victim, Vector3 center, Vector3 point, Vector3 offset, Vector3 momentum, bool head )
	{
		if ( Application.IsDedicatedServer || GameObject.GetPrefab( path )?.GetComponent<PawnBlood>() is not { } blood ) return;
		var normal = (point - center).Normal;
		var impact = (head ? blood.Head : blood.Hit)?.Clone( point + offset );
		if ( !head && impact.IsValid() )
		{
			var direction = normal.WithZ( normal.z * 0.5f );
			int i = 0;
			foreach ( var layer in impact.GetComponentsInChildren<ParticleEffect>() )
			{
				if ( i == 2 ) break;
				var speed = direction * ((i == 0 ? 20 : 220) * Units.InchesPerUnit);
				float spread = (i++ == 0 ? 15 : 40) * Units.InchesPerUnit;
				layer.InitialVelocity = new() { X = new( speed.x - spread, speed.x + spread ), Y = new( speed.y - spread, speed.y + spread ), Z = new( speed.z - spread, speed.z + spread ) };
			}
		}
		var trace = Game.ActiveScene.Trace.IgnoreGameObjectHierarchy( victim ).WithoutTags( "trigger" );
		var wall = trace.Ray( point, point + momentum.Normal * (450 * Units.InchesPerUnit) ).Run();
		if ( wall.Hit && wall.Body?.BodyType == PhysicsBodyType.Static ) blood.Wall.Place( wall.HitPosition, wall.Normal );
		if ( Game.Random.Float() > 0.7f ) return;
		blood.Drip( victim, center, momentum );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void BurstDrips( string path, GameObject owner, Vector3 point, Vector3 momentum, int count )
	{
		if ( Application.IsDedicatedServer || GameObject.GetPrefab( path )?.GetComponent<PawnBlood>() is not { } blood ) return;
		for ( int i = 0; i < count; i++ ) blood.Drip( owner, point, momentum );
	}

	void Drip( GameObject owner, Vector3 center, Vector3 momentum )
	{
		var trace = Game.ActiveScene.Trace.IgnoreGameObjectHierarchy( owner ).WithoutTags( "trigger" );
		var drip = new Vector3( momentum.x * Game.Random.Float(), momentum.y * Game.Random.Float(), momentum.z ).Normal.WithZ( -0.7f );
		var floor = trace.Ray( center, center + drip * (800 * Units.InchesPerUnit) ).Run();
		if ( floor.Hit && floor.Normal.z > 0.9f && floor.Body?.BodyType == PhysicsBodyType.Static ) Floor.Place( floor.HitPosition, floor.Normal );
	}

	internal static void PoppedHead( string path, GameObject head, Vector3 point, Vector3 momentum, Vector3 velocity )
	{
		if ( GameObject.GetPrefab( path )?.GetComponent<PawnBlood>() is not { } blood ) return;
		MountedPawn.PlayBloodMist( blood.Popped, point, momentum * blood.PoppedRatio, velocity );
		AttachedBurst( head, null, blood.Drips );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void AttachedBurst( GameObject owner, string bone, string path, string bloodPath = null, float duration = 0 )
	{
		if ( Application.IsDedicatedServer || !owner.IsValid() || path is null ) return;
		var parent = bone is null ? owner : owner.GetComponent<SkinnedModelRenderer>()?.GetBoneObject( bone );
		if ( !parent.IsValid() || GameObject.GetPrefab( path ) is not { } effect ) return;
		var burst = effect.Clone( global::Transform.Zero, parent );
		if ( duration > 0 && bloodPath is not null && GameObject.GetPrefab( bloodPath )?.GetComponent<PawnBlood>() is { } blood )
			StumpBlood.StartSpraying( parent, blood, duration );
		foreach ( var emitter in burst.GetComponentsInChildren<ParticleEmitter>() )
		{
			emitter.Loop = false;
			emitter.DestroyOnEnd = true;
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void CowHeadHit( string path, string burst, Vector3 position, GameObject owner )
	{
		if ( Application.IsDedicatedServer || GameObject.GetPrefab( path )?.GetComponent<PawnBlood>() is not { } blood ) return;
		GameObject.GetPrefab( burst ?? blood.Popped )?.Clone( position );
		var hit = Game.ActiveScene.Trace.Ray( position, position + Vector3.Down * (200 * Units.InchesPerUnit) ).IgnoreGameObjectHierarchy( owner ).WithoutTags( "trigger" ).Run();
		if ( hit.Hit && hit.Body?.BodyType == PhysicsBodyType.Static ) blood.Wall.Place( hit.HitPosition, hit.Normal );
	}

	internal static void StartPool( string path, GameObject pelvis )
	{
		GameObject.GetPrefab( path )?.Clone( global::Transform.Zero, pelvis );
	}

	protected override void OnStart() => age = 0;

	protected override void OnUpdate()
	{
		if ( age < Delay ) return;
		if ( age >= Delay + Duration )
		{
			GameObject.Destroy();
			return;
		}
		var reach = Vector3.Up * (200 * Units.InchesPerUnit);
		var ground = Scene.Trace.Ray( WorldPosition + reach, WorldPosition - reach ).IgnoreDynamic().WithoutTags( "trigger" ).Run();
		Feeder.Pour( ground, Vector3.Zero );
	}

	protected override void OnDestroy() => Feeder?.ReleasePuddle();
}
