using Sandbox;
using Sandbox.Npcs;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Shocker : Weapon
{
	[Property] public float PrepTime { get; set; }
	[Property] public float EndTime { get; set; }
	[Property] public float DrainRate { get; set; }
	[Property] public float RechargeRate { get; set; }
	[Property] public float Damage { get; set; }
	[Property] public float TraceDeviation { get; set; }
	[Property] public float PlayerReach { get; set; }
	[Property] public float NpcReach { get; set; }
	[Property] public Vector3 Offset { get; set; }
	[Property] public SoundEvent StartSound { get; set; }
	[Property] public SoundEvent EndSound { get; set; }
	[Property] public SoundEvent ContactSound { get; set; }
	[Property] public SoundPointComponent Loop { get; set; }

	[Property] public GameObject TargetEffect { get; set; }
	[Sync( SyncFlags.FromHost )] BaseNpc Target { get; set; }
	BaseNpc visibleTarget;
	GameObject lightning;

	[Sync] bool Discharging { get; set; }
	TimeUntil? preparing;
	SoundHandle intro;
	bool audible;
	float remainder;

	public override bool CanPrimaryAttack() => preparing is null && !Discharging && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		preparing = PrepTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( preparing is { } delay && delay <= 0 )
		{
			preparing = null;
			Discharging = true;
		}
		else if ( Discharging && (!Input.Down( "attack1" ) || !HasPrimaryAmmo()) )
		{
			Discharging = false;
			WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
			SetNextFire( EndTime );
		}
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		bool active = IsActive && Discharging;
		if ( !Application.IsDedicatedServer && active != audible )
		{
			audible = active;
			if ( active ) intro = GameObject.PlaySound( StartSound );
			else if ( IsActive ) GameObject.PlaySound( EndSound );
		}
		if ( WeaponModel is ShockerView view ) view.Glow.Enabled = active;
		if ( Loop.IsValid() ) Loop.Enabled = audible && intro is not { IsPlaying: true };
		if ( Networking.IsHost && !active ) Target = null;
		if ( !Application.IsDedicatedServer ) UpdateTargetEffect( active ? Target : null );
		if ( !Networking.IsHost || !IsHeld ) return;

		// Both directions share the fractional part of the battery charge.
		remainder += Time.Delta * (active ? -DrainRate : RechargeRate);
		if ( !active && remainder > 1 )
		{
			remainder--;
			Inventory.GiveAmmo( PrimaryAmmoType, 1 );
		}
		else if ( active && remainder < 0 && TakePrimaryAmmo() )
		{
			remainder++;
			var aim = AimRay;
			var start = aim.Position + Rotation.LookAt( aim.Forward ) * Offset;
			var hit = TraceWithDeviation( new Ray( start, aim.Forward ), Holder is PlayerController ? PlayerReach : NpcReach, TraceDeviation );
			Target = hit.GameObject?.GetComponentInParent<BaseNpc>();
			if ( !hit.Hit ) return;
			ShootBullet( hit, Damage, 0, ["shock"], hitboxTags: false );
			PlayContact();
		}
	}

	void UpdateTargetEffect( BaseNpc target )
	{
		if ( target == visibleTarget ) return;
		lightning?.Destroy();
		visibleTarget = target;
		if ( !target.IsValid() ) return;

		var parent = target.GameObject;
		var origin = target.GetComponent<Collider>()?.GetWorldBounds().Center ?? target.WorldPosition;
		if ( target.Renderer is { } renderer && renderer.Model is { } model &&
			(model.Bones.GetBone( "MALE01 pelvis" ) ?? model.Bones.GetBone( "Bip01 Pelvis" ) ?? model.Bones.GetBone( "pelvis" )) is { } pelvis )
		{
			renderer.CreateBoneObjects = true;
			parent = renderer.GetBoneObject( pelvis );
			origin = parent.WorldPosition;
		}
		lightning = TargetEffect.Clone( new CloneConfig { Parent = parent, Transform = new Transform( parent.WorldTransform.PointToLocal( origin ) ) } );
	}

	protected override void OnDestroy()
	{
		lightning?.Destroy();
		base.OnDestroy();
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayContact()
	{
		if ( !Application.IsDedicatedServer ) GameObject.PlaySound( ContactSound );
	}

	protected override void OnHolstered()
	{
		preparing = null;
		UpdateTargetEffect( null );
		if ( !IsProxy ) Discharging = false;
		audible = false;
		if ( Loop.IsValid() ) Loop.Enabled = false;
		base.OnHolstered();
	}
}
