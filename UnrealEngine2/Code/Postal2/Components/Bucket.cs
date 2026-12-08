using Sandbox;

namespace UnrealEngine2.Postal2.Weapons;

public sealed class Bucket : Weapon
{
	[Property] public float PrepareTime { get; set; }
	TimeUntil? preparing;
	[Sync] bool drawing { get; set; }
	internal Npcs.MountedPawn ActiveCow { get; private set; }
	float collected;
	TimeUntil nextSearch;
	[Property] public string[] MilkingSounds { get; set; }
	[Sync( SyncFlags.FromHost )] bool collecting { get; set; }
	SoundHandle milkSound;
	[Property] public Material MilkMaterial { get; set; }

	public override bool CanPrimaryAttack() => preparing is null && Holder is PlayerController { Velocity.LengthSquared: 0 } && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => false;

	public override void PrimaryAttack()
	{
		preparing = PrepareTime;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "b_attack" );
		PostWeaponEvent( WeaponEvents.Attack );
	}

	protected override void Think()
	{
		if ( preparing is not { } remaining || remaining > 0 ) return;
		drawing = Input.Down( "attack1" );
		if ( drawing ) return;
		preparing = null;
		WeaponModel?.Renderer?.Animation.Parameters.TryTrigger( "end_cut" );
		SetNextFire( PrimaryDelay );
	}

	protected override void OnUpdate()
	{
		base.OnUpdate();
		if ( ViewModel.IsValid() && preparing is null && Inventory.IsValid() && Inventory.GetAmmo( PrimaryAmmoType ) > 0.75f * PrimaryAmmoType.MaxReserve
			&& ViewModel.GetComponentInChildren<ModelRenderer>() is { } renderer && renderer.Materials.GetOverride( 2 ) != MilkMaterial )
			renderer.Materials.SetOverride( 2, MilkMaterial );
		if ( Networking.IsHost ) collecting = CollectMilk();
		if ( !Application.IsHeadless && IsActive && collecting && milkSound?.IsPlaying != true && MilkingSounds is { Length: > 0 } )
			milkSound = PlayHolderSound( SoundFile.Load( Game.Random.FromArray( MilkingSounds ) ) );
	}

	bool CollectMilk()
	{
		if ( !drawing || !IsActive || Holder is not PlayerController player || !Inventory.IsValid() )
		{
			ActiveCow = null;
			return false;
		}

		if ( !CanMilk( ActiveCow, player ) )
		{
			ActiveCow = null;
			if ( nextSearch > 0 ) return false;
			nextSearch = 0.15f;
			foreach ( var obj in Scene.FindInPhysics( new Sphere( player.WorldPosition, Reach ) ) )
			{
				var cow = obj.GetComponent<Npcs.MountedPawn>();
				if ( !CanMilk( cow, player ) ) continue;
				if ( Scene.Trace.Ray( player.EyeTransform.Position, cow.CollisionCenter ).IgnoreGameObjectHierarchy( player.GameObject )
					.IgnoreGameObjectHierarchy( obj ).WithoutTags( "trigger" ).Run().Hit ) continue;
				ActiveCow = cow;
				break;
			}
		}
		if ( !ActiveCow.IsValid() ) return false;
		float drawn = ActiveCow.DrawMilk( this, Time.Delta );
		if ( drawn <= 0 ) return false;
		collected += drawn;
		int units = (int)(collected + 0.01f);
		if ( units <= 0 ) return true;
		Inventory.GiveAmmo( PrimaryAmmoType, units );
		collected -= units;
		return true;
	}

	const float Reach = 224 * Units.InchesPerUnit;

	static bool CanMilk( Npcs.MountedPawn cow, PlayerController player )
	{
		if ( !cow.IsValid() || cow.Health <= 0 || cow.MilkRemaining <= 0 ) return false;
		var offset = player.WorldPosition - cow.WorldPosition;
		return offset.LengthSquared < Reach * Reach && Vector3.Dot( cow.WorldRotation.Forward, offset.WithZ( 0 ).Normal ) <= -0.5f;
	}

	protected override void OnHolstered()
	{
		drawing = false;
		preparing = null;
		base.OnHolstered();
	}
}
