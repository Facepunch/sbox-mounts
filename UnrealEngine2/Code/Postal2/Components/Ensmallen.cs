using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Ensmallen : Weapon
{
	[Property] public float JabTime { get; set; }
	[Property] public float MissTime { get; set; }
	[Property] public float InjectTime { get; set; }
	[Property] public float FinishTime { get; set; }
	[Property] public float Reach { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public float TargetScale { get; set; }
	[Property] public float ShrinkTime { get; set; }

	TimeUntil? jab, injection;
	TimeUntil nextInjection;
	BaseNpc target;
	bool awaitingContact;

	public override bool CanPrimaryAttack() => !awaitingContact && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		awaitingContact = true;
		jab = JabTime;
		ShootEffects();
	}

	protected override void Think()
	{
		if ( jab is not { } remaining || remaining > 0 ) return;
		jab = null;
		CheckContact( AimRay.Forward );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void CheckContact( Vector3 direction )
	{
		if ( !IsActive || !(direction.LengthSquared is > 0.99f and < 1.01f) || nextInjection > 0 )
		{
			ShowContact( false );
			return;
		}
		var start = AimRay.Position + Rotation.LookAt( direction ) * Offset;
		var hit = Scene.Trace.Ray( start, start + direction * Reach ).IgnoreGameObjectHierarchy( Attacker ).WithoutTags( "trigger" ).Run();
		target = hit.GameObject?.GetComponentInParent<BaseNpc>();
		bool contact = target.IsValid() && target.Health > 0;
		if ( contact ) injection = InjectTime;
		nextInjection = JabTime + (contact ? InjectTime + FinishTime : MissTime);
		ShowContact( contact );
	}

	[Rpc.Owner( NetFlags.HostOnly )]
	void ShowContact( bool contact )
	{
		if ( !awaitingContact ) return;
		awaitingContact = false;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( contact ? "inject" : "miss" );
		SetNextFire( contact ? InjectTime + FinishTime : MissTime );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( !Networking.IsHost || injection is not { } remaining || remaining > 0 ) return;
		injection = null;
		if ( IsActive && target.IsValid() && target.Health > 0 )
			target.GameObject.Components.GetOrCreate<ShrinkingTarget>().Begin( target, TargetScale, ShrinkTime );
	}

	protected override void OnHolstered()
	{
		jab = injection = null;
		target = null;
		awaitingContact = false;
		base.OnHolstered();
	}
}
