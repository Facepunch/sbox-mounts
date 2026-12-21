using Sandbox;
using Sandbox.Npcs;
using System.Collections.Generic;

namespace UnrealEngine2.Postal2.Weapons;

public class MeleeWeapon : Weapon
{
	public record struct SwingAnimation( string Trigger, float Duration, float Contact, float Variation );
	[Property] public SwingAnimation[] PrimarySwings { get; set; }
	[Property] public SwingAnimation[] SecondarySwings { get; set; }
	public record struct SwingAlert( float Windup, float Release );
	[Property] public SwingAlert PrimaryAlert { get; set; }
	[Property] public SwingAlert SecondaryAlert { get; set; }
	internal bool CanBeBlocked => PrimaryAlert != default || SecondaryAlert != default;
	[Property] public bool IsBaton { get; set; }
	[Property] public string PawnFiringMode { get; set; }
	internal static bool HasNpcSwing( string mode ) => mode is "FISTS" or "SHOVEL1" or "BATON1" or "BASEBALLBAT1";
	[Property] public float TraceDeviation { get; set; }
	[Property] public float PlayerRange { get; set; }
	[Property] public float NpcRange { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float? MultiplayerDamage { get; set; }
	[Property] public float PrimaryContact { get; set; }
	[Property] public float SecondaryContact { get; set; }
	[Property] public Vector3 ThrowOffset { get; set; }

	protected Vector3 ThrowOrigin( Vector3 direction, float radius )
	{
		var rotation = Holder is PlayerController player ? player.EyeTransform.Rotation : Rotation.LookAt( direction );
		return AimRay.Position + rotation * ThrowOffset + direction * radius;
	}
	[Property] public float SpeedVariation { get; set; }
	public record struct WallEffects( GameObject Smoke, GameObject Dirt, GameObject Sparks, bool SoundAtContact, float SparkChance = 0.15f, bool StaticOnly = false, bool StaticDirt = false );
	[Property] public WallEffects WallImpact { get; set; }
	[Property] public string PrimaryDamageTag { get; set; }
	[Property] public string AlternateDamageTag { get; set; }
	[Property] public bool CuttingAlternate { get; set; }
	[Property] public string ImpactSoundPath { get; set; }
	[Property] public string BodySoundPath { get; set; }
	[Property] public string AlternateBodySoundPath { get; set; }
	[Property] public SoundEvent AlternateSwingSound { get; set; }

	TimeUntil? contact;
	TimeUntil swingEnd;
	internal override bool IsFiring => swingEnd > 0;
	internal string SwingTrigger { get; private set; }
	protected bool Alternate { get; private set; }

	public override void PrimaryAttack() => Swing( false );
	public override void SecondaryAttack() => Swing( true );

	void Swing( bool secondary )
	{
		Alternate = secondary;
		if ( (secondary ? SecondarySwings : PrimarySwings) is { Length: > 0 } swings )
		{
			var swing = PickSwing( swings );
			StartSwing( swing.Trigger, swing.Duration, swing.Contact, Game.Random.Float( 0, swing.Variation ) );
			return;
		}
		float extra = secondary ? 0 : Game.Random.Float( 0, SpeedVariation );
		StartSwing( secondary ? "b_attack2" : "b_attack", secondary ? SecondaryDelay : PrimaryDelay, secondary ? SecondaryContact : PrimaryContact, extra );
	}

	protected virtual SwingAnimation PickSwing( SwingAnimation[] swings ) => Game.Random.FromArray( swings );

	protected void StartSwing( string trigger, float duration, float hitTime, float extra, float tween = 0 )
	{
		float swingTime = tween + duration / (1 + extra);
		SetNextFire( swingTime );
		contact = tween + hitTime / (1 + extra);
		PlaySwing( trigger, extra, Alternate, swingTime );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	protected void PlaySwing( string trigger, float extra, bool secondary, float duration )
	{
		SwingTrigger = trigger;
		swingEnd = duration;
		if ( Networking.IsHost ) AlertNearbyPawns( (secondary ? SecondaryAlert : PrimaryAlert).Release );
		PostWeaponEvent( WeaponEvents.Attack );
		if ( Application.IsDedicatedServer ) return;
		if ( WeaponModel?.Renderer is { } renderer )
		{
			renderer.Animation.Parameters.TrySet( "fire_speed_extra", extra );
			renderer.Animation.Parameters.TryTrigger( trigger );
		}
		var sound = secondary ? AlternateSwingSound ?? AttackSound : AttackSound;
		if ( sound is not null && GameObject.PlaySound( sound ) is { } handle && handle.IsValid() && Network.IsOwner )
			handle.SpacialBlend = 0;
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	protected void AlertWindup( bool secondary ) => AlertNearbyPawns( (secondary ? SecondaryAlert : PrimaryAlert).Windup );

	void AlertNearbyPawns( float radius )
	{
		if ( radius <= 0 || !IsHeld || !IsActive ) return;
		var center = HolderCenter;
		var forward = Attacker.WorldRotation.Forward;
		var reach = NpcRange;
		if ( Holder is PlayerController player )
		{
			forward = Rotation.FromYaw( player.EyeAngles.yaw ).Forward;
			reach = PlayerRange;
		}
		else if ( Attacker.GetComponent<NavMeshAgent>() is { } agent )
		{
			center += Vector3.Up * (agent.Height * 0.5f);
		}
		center += forward * (reach * 0.5f);
		var seen = new HashSet<Npcs.MountedPawn>();
		foreach ( var obj in Scene.FindInPhysics( new Sphere( center, radius ) ) )
			if ( obj.GetComponentInParent<Npcs.MountedPawn>() is { } npc && seen.Add( npc ) )
				npc.NoticeSwing( Attacker, center );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( contact is not { } time || time > 0 ) return;
		contact = null;
		if ( !IsHeld ) return;
		Strike();
	}

	protected virtual void Strike()
	{
		var ray = Holder is Npcs.MountedPawn pawn ? pawn.WeaponAim( ThrowOffset ) : AimRay;
		float reach = Owner.IsValid() ? PlayerRange : NpcRange;
		var direct = TraceWithDeviation( ray, reach, TraceDeviation );
		var struck = new HashSet<Component>();
		if ( direct.Hit )
		{
			if ( ImpactTarget( direct.GameObject ) is { } target ) struck.Add( target );
			Hit( direct );
		}

		// The swing also covers a sphere halfway along the direct trace.
		var sweep = new Sphere( ray.Project( reach * 0.5f ), reach * 0.5f );
		foreach ( var obj in Scene.FindInPhysics( sweep ) )
		{
			if ( !obj.IsValid() || ImpactTarget( obj ) is not { } target || struck.Contains( target ) || target.GameObject == Attacker ) continue;
			if ( target is Prop { IsStatic: true } || target is BaseNpc npc && npc.GetDisposition( Attacker ) == Disposition.Friendly ) continue;
			// Unreal tests the actor's center, even when its collision extends into the swing.
			var point = target is ModelPhysics model ? model.MassCenter : target.GameObject.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
			if ( point.DistanceSquared( sweep.Center ) >= sweep.Radius * sweep.Radius ) continue;
			var offset = point - ray.Position;
			var side = BulletTrace( new Ray( ray.Position, offset.Normal ), offset.Length + 1, 0 ).Run();
			if ( !side.Hit || ImpactTarget( side.GameObject ) != target ) continue;
			struck.Add( target );
			Hit( side );
		}
		if ( !direct.Hit && struck.Count == 0 ) OnMiss();
	}

	protected virtual void OnMiss() { }

	static Component ImpactTarget( GameObject obj ) => obj?.GetComponentInParent<IDamageable>() as Component
		?? obj?.GetComponentInParent<ModelPhysics>() as Component ?? obj?.GetComponentInParent<Rigidbody>();

	protected virtual void Hit( SceneTraceResult hit )
	{
		var npc = hit.GameObject?.GetComponentInParent<BaseNpc>();
		bool pawn = npc.IsValid() || hit.GameObject?.GetComponentInParent<PlayerController>() is not null;
		ApplyHit( hit );
		if ( !pawn ) PlayImpact( Impact.Solid, hit.HitPosition, hit.Normal, hit.Body is null || hit.Body.BodyType == PhysicsBodyType.Static );
		else if ( Alternate ) PlayImpact( Impact.AlternateBody, BodyImpactPosition( hit ) );
		else if ( !CuttingAlternate || npc is not null && (!npc.IsValid() || npc.Health <= 0) ) PlayImpact( Impact.Body, BodyImpactPosition( hit ) );
	}

	protected virtual void ApplyHit( SceneTraceResult hit ) =>
		ApplyMeleeHit( hit, Alternate && CuttingAlternate ? "slash" : "blunt" );

	protected virtual string GetDamageTag( SceneTraceResult hit ) => Alternate ? AlternateDamageTag : PrimaryDamageTag;

	protected void ApplyMeleeHit( SceneTraceResult hit, string type, float? damage = null )
	{
		TagSet tags = ["melee", type];
		if ( GetDamageTag( hit ) is { } tag )
		{
			tags.Add( tag );
			if ( tag == "sledge" ) tags.Add( "crush" );
			if ( tag is "machete" or "scythe" ) tags.Add( "sever" );
		}
		ShootBullet( hit, damage ?? (Networking.IsActive ? MultiplayerDamage ?? Damage : Damage), 0, tags, hitboxTags: false );
	}

	enum Impact : byte { Solid, Body, AlternateBody }

	void PlayImpact( Impact impact, Vector3 position, Vector3 normal = default, bool staticHit = false )
	{
		bool wall = impact == Impact.Solid && WallImpact.Smoke.IsValid() && (staticHit || !WallImpact.StaticOnly);
		PresentImpact( (byte)impact, position, normal, wall, wall && WallImpact.Dirt.IsValid() && (staticHit || !WallImpact.StaticDirt) && Game.Random.Float() < 0.3f,
			wall && WallImpact.Sparks.IsValid() && Game.Random.Float() < WallImpact.SparkChance );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PresentImpact( byte kind, Vector3 position, Vector3 normal, bool smoke, bool dirt, bool sparks )
	{
		if ( Application.IsDedicatedServer ) return;
		if ( (Impact)kind == Impact.Solid )
		{
			if ( smoke )
			{
				var rotation = Rotation.LookAt( normal );
				WallImpact.Smoke.Clone( position, rotation );
				if ( dirt ) WallImpact.Dirt.Clone( position, rotation );
				if ( sparks ) WallImpact.Sparks.Clone( position, rotation );
				if ( Networking.IsActive || !WallImpact.SoundAtContact ) position = WorldPosition;
			}
			else if ( !CuttingAlternate ) position = WorldPosition;
		}
		var sound = (Impact)kind switch { Impact.Solid => LoadSample( ImpactSoundPath ), Impact.Body => GetBodySound( false ), Impact.AlternateBody => GetBodySound( true ), _ => null };
		if ( sound is null ) return;
		var handle = Sound.PlayFile( sound, 1, Game.Random.Float( 0.96f, 1.04f ) );
		if ( handle.IsValid() ) handle.Position = position;
	}

	protected virtual SoundFile GetBodySound( bool secondary ) => LoadSample( secondary ? AlternateBodySoundPath : BodySoundPath );

	protected static SoundFile LoadSample( string path ) => path is null ? null : SoundFile.Load( path );
	protected virtual Vector3 BodyImpactPosition( SceneTraceResult hit ) => WorldPosition;

	protected override void OnHolstered()
	{
		contact = null;
		swingEnd = 0;
		base.OnHolstered();
	}
}
