using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Kick : MeleeWeapon
{
	[Property] public float Momentum { get; set; }
	[Property] public float DisplayFov { get; set; }
	[Property] public float MissRange { get; set; }
	internal const string MissStimulus = "postal2.missed_kick";

	bool kicking;
	bool hasKicked;
	protected override float ViewFov( float aspect ) => DisplayFov;
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		kicking = true;
		StartSwing( "b_attack", PrimaryDelay, PrimaryContact, Game.Random.Float( 0, SpeedVariation ), hasKicked ? FireTweenDuration : 0 );
		hasKicked = true;
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		kicking &= NextPrimaryFire > 0;
		if ( ViewModel.IsValid() ) ViewModel.GetComponent<BaseWeaponModel>().Renderer.RenderOptions.Overlay = kicking;
	}

	protected override void ApplyHit( SceneTraceResult hit )
	{
		if ( hit.GameObject?.GetComponentInParent<Npcs.DeadBodyMarker>() is { } body ) ReportBodyKick( body );
		float scale = Owner is { IsOnGround: false } ? 2 : Owner is { IsDucking: true } ? 1f / 3 : 1;
		var aim = Owner?.EyeTransform.Rotation ?? Rotation.LookAt( AimRay.Forward );
		var push = (aim.Forward + aim.Up) * 0.5f;
		if ( push.z < 0.5f ) push.z = Game.Random.Float( 0.25f, 0.5f );
		ShootBullet( hit with { Direction = push.Normal }, Damage * scale, Momentum * scale * push.Length, ["melee", "blunt"], hitboxTags: false );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ReportBodyKick( Npcs.DeadBodyMarker body )
	{
		if ( !IsActive || !IsHeld || !body.IsValid() ) return;
		var origin = AimRay.Position;
		var reach = Holder is PlayerController ? PlayerRange : NpcRange;
		if ( body.GameObject.GetBounds().ClosestPoint( origin ).DistanceSquared( origin ) <= reach * reach )
			body.Kicker = Attacker;
	}

	protected override void OnMiss() => ReportMiss();

	[Rpc.Host( NetFlags.OwnerOnly )]
	void ReportMiss()
	{
		if ( IsActive && Holder is PlayerController player && MissRange > 0 )
			Scene.GetSystem<NpcSystem>().EmitStimulus( MissStimulus, player.WorldPosition, player.GameObject, MissRange );
	}

	protected override void OnHolstered()
	{
		kicking = false;
		hasKicked = false;
		base.OnHolstered();
	}
}
