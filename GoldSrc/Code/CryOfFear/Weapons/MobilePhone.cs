using GoldSrc.HalfLife;
using GoldSrc.Maps;

namespace GoldSrc.CryOfFear;

[Title( "Mobile Phone" ), Category( "Cry of Fear" )]
[WeaponPickup( "mobile", null, 0, WeaponBucket.Equipment, 0, SelectionBucket = 1, Weight = 1, ModelDirectory = "models/weapons/mobile", Mount = "cof" )]
public sealed partial class MobilePhone : PortableLight
{
	const float InsertTime = 1;
	const float ReplaceTime = 2;

	[Property, Hide, Sync( SyncFlags.FromHost )] public bool BatteryDead { get; set; }

	PhoneBattery _replacement;
	TimeUntil? _insertAt;
	TimeUntil _repairAt;

	internal override bool BeamAvailable => !BatteryDead;
	internal override string CookieName => "flashlight";
	internal override string ToggleSequence => Lit ? "flashtosms" : "smstoflash";
	internal override float ToggleDelay => Lit ? 0.66f : 0.23f;
	internal override bool KeepLampMode => true;
	internal override float StrikeDelay => 0.133f;
	internal override bool SwingSoundAtImpact => false;
	internal override string WorldModelPath => "models/weapons/mobile/w_mobile.mdl";
	internal override string DeploySequence => Lit ? "draw_flash" : "draw_sms";
	internal override (string Name, float? Delay) IdleAnimation =>
		(CallInProgress ? "raise_idle" : Lit ? "idle_flash" : "idle_sms", null);

	internal override void Configure()
	{
		base.Configure();
		DeployTime = 14f / 30;
		PrimaryDelay = 1;
	}

	public override bool CanPrimaryAttack() => !_dialPad.IsValid() && !CallInProgress && base.CanPrimaryAttack();
	public override bool CanSecondaryAttack() => !_dialPad.IsValid() && !CallInProgress && base.CanSecondaryAttack();

	public override void SecondaryAttack()
	{
		BeginSwing( Lit ? "flash_punch" : "sms_punch", Ballistics.Damage, SecondaryDelay );
		SetNextFire( SecondaryDelay );
	}

	protected override void OnEquipped()
	{
		base.OnEquipped();
		ApplyScreen();
		if ( Networking.IsHost && MessagePending ) _showMessageAt = DeployTime;
	}

	internal void DisableBattery()
	{
		if ( !Networking.IsHost ) return;
		BatteryDead = true;
		MessagePending = false;
	}

	public override bool CanReload()
	{
		if ( CallInProgress || !IsActive || !Owner.IsValid() )
			return false;

		return BatteryDead
			? _replacement is null && NextPrimaryFire <= 0 && NextSecondaryFire <= 0 && Inventory?.Items.OfType<PhoneBattery>().Any() == true
			: CanOpenDialPad();
	}

	public override void Reload()
	{
		if ( BatteryDead ) BeginBatteryReplacement();
		else if ( CanReload() ) OpenDialPad();
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void BeginBatteryReplacement()
	{
		if ( !BatteryDead || !CanReload() || MapState.PlayerVitals( Owner ) is not { Health: > 0 } ) return;
		_replacement = Inventory.Items.OfType<PhoneBattery>().First();
		_insertAt = InsertTime;
		_repairAt = ReplaceTime;
		PlayPhoneSequence( Lit ? "holster_flash" : "holster_sms", ReplaceTime );
		ContentMount?.NpcAudio.Emit( "weapons/sleeve_generic2.wav", Owner.EyePosition, attenuation: 0.8f );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	void PlayPhoneSequence( string sequence, float cooldown )
	{
		if ( IsProxy ) return;
		SetNextFire( cooldown );
		ViewModel?.GetComponent<StudioWeaponView>()?.Play( sequence, idleAfter: cooldown );
	}

	protected override bool OnHolstering( BaseInventoryItem next ) =>
		!CallInProgress && _replacement is null && base.OnHolstering( next );

	protected override void OnHolstered()
	{
		CloseDialPad();
		_replacement = null;
		_insertAt = null;
		base.OnHolstered();
	}

	protected override void OnUpdate()
	{
		if ( Networking.IsHost && _replacement is not null ) UpdateBatteryReplacement();
		if ( Networking.IsHost && MessagePending ) ShowPendingMessage();
		if ( !IsProxy && _appliedScreen != VisibleScreen ) ApplyScreen();
		base.OnUpdate();
	}

	void UpdateBatteryReplacement()
	{
		if ( !IsActive || !Owner.IsValid() ) return;
		if ( _insertAt is { } insert && insert <= 0 )
		{
			_insertAt = null;
			if ( _replacement.IsValid() && _replacement.Inventory == Inventory )
				ContentMount?.NpcAudio.Emit( "weapons/rifle/rifle_insert.wav", Owner.EyePosition, attenuation: 0.8f );
		}
		if ( _repairAt > 0 ) return;

		var battery = _replacement;
		_replacement = null;
		if ( battery.IsValid() && battery.Inventory == Inventory && MapState.PlayerVitals( Owner ) is { Health: > 0 } )
		{
			Inventory.Remove( battery );
			BatteryDead = false;
			MessageScreen = 0;
			LowBattery = false;
		}
		PlayPhoneSequence( DeploySequence, 0.5f );
	}
}
