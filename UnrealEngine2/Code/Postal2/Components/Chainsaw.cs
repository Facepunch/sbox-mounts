using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public class Chainsaw : BloodMeleeWeapon
{
	[Property] public string SeverTag { get; set; }
	[Property] public string BodyTag { get; set; }
	[Property] public float StartDuration { get; set; }
	[Property] public float CutDuration { get; set; }
	[Property] public float EndDuration { get; set; }
	[Property] public float FuelRate { get; set; }
	[Property] public float HitInterval { get; set; }
	[Property] public float SpinUp { get; set; }
	[Property] public float SpinDown { get; set; }
	[Property] public SoundPointComponent Motor { get; set; }
	[Property] public SoundPointComponent IdleMotor { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public Material[] ChainSkins { get; set; }
	[Property] public SoundFile[] BodySounds { get; set; }
	public enum MotorState : byte { Silent, Idle, Cutting }
	[Sync] MotorState motorState { get; set; }
	TimeUntil? starting, cycle;
	float fuel, hitTime;
	protected float BladeSpeed { get; private set; }
	int bodyHits;
	bool hitPawn;

	public override bool CanPrimaryAttack() => starting is null && cycle is null && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => starting is null && cycle is null && HasPrimaryAmmo() && base.CanSecondaryAttack();

	public override void PrimaryAttack()
	{
		starting = StartDuration;
		motorState = MotorState.Silent;
		if ( SpinUp <= 0 ) PlayMotorSound( true );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	public override void SecondaryAttack()
	{
		if ( SpinUp > 0 || Ammo1 <= 1 ) motorState = MotorState.Silent;
		base.SecondaryAttack();
	}

	protected override void Think()
	{
		if ( starting is { } delay && delay <= 0 )
		{
			starting = null;
			BladeSpeed = SpinUp > 0 ? 0 : 1;
			cycle = NextCut() + delay;
			if ( SpinUp > 0 ) PlayMotorSound( true );
		}
		float coasting = SpinDown > 0 ? BladeSpeed.Approach( 0, Time.Delta / SpinDown ) : BladeSpeed;
		if ( SpinDown > 0 ) RotateBlade( coasting );
		if ( cycle is not { } remaining )
		{
			BladeSpeed = coasting;
			if ( starting is null && NextPrimaryFire <= 0 ) motorState = MotorState.Idle;
			return;
		}
		bool released = !Input.Down( "attack1" ) || !HasPrimaryAmmo();
		// At a clip boundary the animation can end the stream before the blade ticks.
		bool clipEnded = remaining <= 0.000001f;
		if ( clipEnded && released )
		{
			BladeSpeed = coasting;
			EndCut( remaining );
			return;
		}
		float cuttingTime = Time.Delta;
		if ( BladeSpeed < 1 && SpinUp > 0 )
		{
			// The original blade loses speed in its global tick before the spin-up state accelerates it.
			BladeSpeed = coasting.Approach( 1, Time.Delta / SpinUp );
			// Reaching full speed ends spin-up. The cutting loop starts on the next tick.
			cuttingTime *= BladeSpeed < 1 ? BladeSpeed : 0;
		}
		if ( BladeSpeed >= 1 ) motorState = MotorState.Cutting;
		fuel -= cuttingTime * FuelRate;
		if ( fuel < 0 && TakePrimaryAmmo() ) fuel++;
		hitTime += cuttingTime;
		if ( hitTime >= HitInterval && HasPrimaryAmmo() )
		{
			hitTime -= HitInterval;
			Strike();
		}
		if ( SpinUp <= 0 && !clipEnded ) return;
		// Animation-driven cycles carry any unused frame time into the next clip.
		float carry = SpinUp > 0 ? 0 : (float)remaining;
		if ( Input.Down( "attack1" ) && HasPrimaryAmmo() )
		{
			if ( clipEnded ) cycle = NextCut() + remaining;
		}
		else
		{
			EndCut( carry );
		}
	}

	float NextCut() => FireTweenDuration + CutDuration / (1 + (SpinUp > 0 && BladeSpeed < 1 ? 0 : Game.Random.Float( 0, SpeedVariation )));

	protected virtual void RotateBlade( float speed ) { }

	void EndCut( float carry )
	{
		cycle = null;
		motorState = MotorState.Silent;
		PlayMotorSound( false );
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
		SetNextFire( EndDuration + carry );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayMotorSound( bool start )
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( start ? StartSound : EndSound );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( Motor.IsValid() ) Motor.Enabled = IsActive && motorState == MotorState.Cutting;
		if ( IdleMotor.IsValid() ) IdleMotor.Enabled = IsActive && motorState == MotorState.Idle;
	}

	protected override void Strike()
	{
		if ( !cycle.HasValue && !TakePrimaryAmmo() ) return;
		hitPawn = false;
		base.Strike();
	}

	protected override bool AdvancesBloodStage( SceneTraceResult hit )
	{
		if ( hitPawn || !(hit.GameObject.GetComponentInParent<BaseNpc>().IsValid() || hit.GameObject.GetComponentInParent<PlayerController>().IsValid()) ) return false;
		hitPawn = true;
		if ( ++bodyHits < 12 && cycle.HasValue && BloodStage > 0 ) return false;
		bodyHits = 0;
		return true;
	}

	protected override void ApplyBloodStage( int stage )
	{
		base.ApplyBloodStage( stage );
		if ( ChainSkins is not { Length: > 0 } ) return;
		var chain = ChainSkins[stage - 1];
		ApplySkin( ViewModel, 1, chain );
		ApplySkin( WorldModel, 1, chain );
	}

	protected bool IsCutting => cycle.HasValue;
	protected virtual float SwingMultiplier => 5;
	protected virtual string SwingDamageTag => SeverTag;

	protected override void ApplyHit( SceneTraceResult hit )
	{
		var ray = Holder is Npcs.MountedPawn holder ? holder.WeaponAim( ThrowOffset ) : AimRay;
		var reach = Owner.IsValid() ? PlayerRange : NpcRange;
		bool sever = false;
		if ( hit.GameObject.GetComponentInParent<Npcs.CorpseDamage>() is not null )
		{
			hit = hit with { HitPosition = ray.Project( reach * 0.5f ) };
			sever = true;
		}
		else if ( hit.GameObject.GetComponentInParent<Npcs.MountedPawn>() is { Limbs.Bones: not null } pawn )
		{
			var contact = BladeContact( pawn, ray, Attacker.WorldRotation.Forward, reach );
			hit = hit with { HitPosition = contact.Position };
			sever = contact.Sever;
		}

		var tag = sever ? SeverTag : IsCutting ? BodyTag : SwingDamageTag;
		TagSet tags = ["melee", "slash", "chainsaw"];
		if ( tag is not null ) tags.Add( tag );
		if ( tag is "machete" or "scythe" ) tags.Add( "sever" );
		ShootBullet( hit, Damage * (sever || IsCutting ? 1 : SwingMultiplier), 0, tags, hitboxTags: false );
	}

	static (Vector3 Position, bool Sever) BladeContact( Npcs.MountedPawn pawn, Ray ray, Vector3 facing, float reach )
	{
		var point = ray.Project( reach );
		if ( pawn.Neck.IsValid() && point.z > pawn.Neck.WorldPosition.z - 10 * Units.InchesPerUnit ) return (point, true);
		var center = pawn.CollisionCenter;
		var approach = (ray.Position - center).WithZ( 0 ).Normal;
		var angle = approach.Dot( pawn.WorldRotation.Forward );
		if ( point.z >= center.z - 25 * Units.InchesPerUnit && approach.Dot( facing ) <= -0.995f && System.MathF.Abs( angle ) >= 0.8f )
			return (point, false);

		var left = angle * approach.Cross( facing ).z > 0;
		var radius = pawn.GetComponent<NavMeshAgent>( true ).Radius * pawn.WorldScale.x;
		return ((center + pawn.WorldRotation.Left * (left ? 2 * radius : -2 * radius)).WithZ( point.z ), true);
	}
	protected override Vector3 BodyImpactPosition( SceneTraceResult hit ) => hit.HitPosition;
	protected override SoundFile GetBodySound( bool secondary ) => Game.Random.FromArray( BodySounds );

	protected override void OnHolstered()
	{
		starting = cycle = null;
		if ( !IsProxy ) motorState = MotorState.Silent;
		if ( Motor.IsValid() ) Motor.Enabled = false;
		if ( IdleMotor.IsValid() ) IdleMotor.Enabled = false;
		base.OnHolstered();
	}
}
