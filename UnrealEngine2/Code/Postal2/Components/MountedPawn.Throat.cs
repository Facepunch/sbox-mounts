using Sandbox;
using System.Linq;

namespace UnrealEngine2.Postal2.Npcs;

public sealed partial class MountedPawn
{
	[Property] public bool CanBeBackstabbed { get; set; }
	[Property] public string ThroatSpout { get; set; }
	bool throatCut, throatCrawl;
	Vector3? punctureDirection;
	public record struct PunctureEffects( string Mist, string Spout, float ImpactRatio );
	[Property] public PunctureEffects Puncture { get; set; }

	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void PlayBloodMist( string effect, Vector3 position, Vector3 velocity, Vector3 ownerVelocity )
	{
		if ( Application.IsDedicatedServer || effect is null || GameObject.GetPrefab( effect ) is not { } prefab ) return;
		var layers = prefab.Clone( position ).GetComponentsInChildren<ParticleEffect>().ToArray();
		if ( layers.Length == 0 ) return;
		for ( int i = 0; i < layers.Length - 1; i++ )
		{
			var layer = layers[i];
			var ranges = layer.InitialVelocity;
			layer.InitialVelocity = new()
			{
				X = new( ranges.X.Constants.x, ranges.X.Constants.y + ownerVelocity.x ),
				Y = new( ranges.Y.Constants.x, ranges.Y.Constants.y + ownerVelocity.y ),
				Z = new( ranges.Z.Constants.x, ranges.Z.Constants.y + ownerVelocity.z )
			};
		}
		layers[^1].InitialVelocity = new() { X = new( 0, velocity.x ), Y = new( 0, velocity.y ), Z = new( 0, velocity.z ) };
	}

	void CutThroat( DamageInfo hit )
	{
		throatCut = true;
		var fleeing = Health > 0 && Animation.IsGrounded && CrawlHull.IsValid();
		BloodSpout.Attach( Neck, ThroatSpout, BloodEffect, this, hit.Attacker, fleeing );
		if ( fleeing )
		{
			GetComponent<CarriedAccessories>()?.Drop();
			TossWeapon();
			FleeFromThreat( hit.Attacker );
		}
	}

	internal void CrawlFromWound( GameObject attacker )
	{
		throatCrawl = true;
		GetSchedule<WoundedCrawlSchedule>().Attacker = attacker;
		EndCurrentSchedule();
	}
}

public sealed class BloodSpout : Component
{
	const float Duration = 12;

	internal static void Attach( GameObject bone, string path, string bloodPath, MountedPawn victim = null, GameObject attacker = null, bool fleeing = false, Vector3 direction = default, PawnFluidStream vomit = null )
	{
		var obj = new GameObject( bone, false, "Blood spout" ) { NetworkMode = NetworkMode.Object };
		var spout = obj.AddComponent<BloodSpout>();
		spout.DirectionOffset = direction;
		if ( bloodPath is not null ) spout.BloodPrefab = GameObject.GetPrefab( bloodPath );
		spout.Victim = victim;
		spout.Attacker = attacker;
		spout.Fleeing = fleeing;
		spout.Effect = vomit.IsValid() ? vomit.Prefab : GameObject.GetPrefab( path );
		spout.VomitSplash = vomit?.SplashPrefab;
		spout.Expires = Duration;
		obj.Enabled = true;
		obj.NetworkSpawn( true, null );
	}

	[Property] public Vector3 DirectionOffset { get; set; }
	[Property] public MountedPawn Victim { get; set; }
	[Property] public GameObject Attacker { get; set; }
	[Property] public GameObject Effect { get; set; }
	[Sync( SyncFlags.FromHost )] public TimeUntil Expires { get; set; }
	internal bool Fleeing { get; set; }
	[Property] public GameObject VomitSplash { get; set; }
	[Property] public GameObject BloodPrefab { get; set; }
	ParticleEffect[] layers;
	PawnBlood blood;
	Weapons.PuddleFeeder pool;
	Weapons.FluidArc arc;
	readonly Weapons.FluidSplash splash = new();
	SoundHandle loop;
	Vector3 acceleration;

	protected override void OnStart()
	{
		if ( !Effect.IsValid() ) return;
		blood = BloodPrefab?.GetComponent<PawnBlood>();
		if ( blood.IsValid() )
		{
			arc = new( blood.StreamSamples, WorldPosition );
			acceleration = Effect.GetComponentInChildren<Base.StripRenderer>( true ).Effect.ForceDirection;
			if ( Networking.IsHost && !VomitSplash.IsValid() )
			{
				var source = blood.StreamPool;
				pool = GameObject.AddComponent<Weapons.PuddleFeeder>();
				pool.PuddlePrefab = source.PuddlePrefab;
				pool.PuddleRate = source.PuddleRate;
				pool.PuddleDelay = source.PuddleDelay;
				pool.ContactRadius = source.ContactRadius;
			}
			if ( !Application.IsDedicatedServer && !VomitSplash.IsValid() && blood.StreamSound is not null ) loop = Sound.Play( blood.StreamSound, WorldPosition );
		}
		if ( Application.IsDedicatedServer ) return;
		var stream = Effect.Clone( global::Transform.Zero, GameObject );
		stream.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		layers = stream.GetComponentsInChildren<ParticleEffect>().ToArray();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost )
		{
			if ( Expires <= 0 )
			{
				if ( Victim.IsValid() && Victim.Health > 0 )
				{
					var hit = new DamageInfo( Victim.Health, Attacker, GameObject ) { Position = WorldPosition };
					hit.Tags.Add( "slash" );
					((IDamageable)Victim).OnDamage( hit );
				}
				GameObject.Destroy();
				return;
			}
			if ( Fleeing && Expires <= Duration - 5 && Victim.IsValid() && Victim.Health > 0 )
			{
				Fleeing = false;
				Victim.CrawlFromWound( Attacker );
			}
		}
		if ( layers is null && arc is null ) return;
		float elapsed = (Duration - (float)Expires).Clamp( 0, Duration );
		var speed = (100 + elapsed % 0.8f * (300 - 10 * elapsed)) * Units.InchesPerUnit;
		var direction = (WorldRotation.Forward + DirectionOffset).Normal;
		var velocity = (direction.WithZ( -direction.z ) + Vector3.Up) * speed;
		if ( layers is not null ) Weapons.FluidPour.SetVelocity( layers, velocity, blood?.StreamVariance ?? 0 );
		if ( arc is null ) return;
		var contact = arc.Trace( Scene.Trace.IgnoreDynamic().WithoutTags( "trigger" ), WorldPosition, velocity, acceleration, blood.StreamInterval, Time.Delta );
		if ( pool.IsValid() ) pool.Pour( contact, Vector3.Zero );
		if ( !Application.IsDedicatedServer ) splash.Update( VomitSplash ?? blood.Splash, contact, 40 * Units.InchesPerUnit );
		if ( loop.IsValid() ) loop.Position = WorldPosition;
	}

	protected override void OnDestroy()
	{
		pool?.ReleasePuddle();
		splash.Stop();
		loop?.Stop();
	}
}
