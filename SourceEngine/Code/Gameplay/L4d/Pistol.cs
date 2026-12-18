using System;

namespace Source1.L4d;

public class Pistol : Firearm
{
	[Sync( SyncFlags.FromHost ), Change( nameof( OnPairedChanged ) )]
	public bool Paired { get; private set; }
	bool HasPair => Paired || this is DualPistols;
	const string Pickup = "Dual_Pistol_Pickup";
	internal override IEnumerable<(string Name, bool Loop)> AdditionalViewSequences => HasPair ? [(Pickup, false)] : [];

	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		var held = inventory.GetComponentsInChildren<Pistol>( true )
			.FirstOrDefault( p => p != this && MountContent.OfWeapon( p ) == MountContent.OfWeapon( this ) && p.Slot >= 0 && p.Inventory == inventory && !p.GameObject.IsDestroyed );
		if ( held is null ) return base.OnAdding( inventory );
		if ( held.HasPair ) return false;

		var rounds = (held.Clip1 < 0 ? held.ClipMaxSize : held.Clip1) + (Clip1 < 0 ? ClipMaxSize : Clip1);
		held.CancelReload();
		held.Paired = true;
		held.Clip1 = Math.Min( rounds, held.ClipMaxSize );
		GameObject.Destroy();
		return false;
	}

	void OnPairedChanged( bool previous, bool paired )
	{
		if ( !paired ) return;
		var pair = GameObject.GetPrefab( $"mount://{MountContent.OfWeapon( this )}/entities/weapons/pistol_dual.prefab" )?.GetComponent<DualPistols>( true );
		if ( pair is null ) return;
		ViewModelPrefab = pair.ViewModelPrefab;
		WorldModelPrefab = pair.WorldModelPrefab;
		HoldType = pair.HoldType;
		ReleaseHold();
		HoldGraph = pair.HoldGraph;
		DisplayName = pair.DisplayName;
		DisplayIcon = pair.DisplayIcon;
		ClipMaxSize = pair.ClipMaxSize;
		var model = DroppedGameObject?.GetComponent<MountedModel>( true );
		if ( model.IsValid() ) model.ChangeModel( pair.DroppedGameObject.GetComponent<MountedModel>( true ).ModelPath );
		ResetWeaponSetup();
		_ = WeaponSetup.ConfigureWeapon( this );
		if ( !IsActive ) return;
		DestroyViewModel();
		CreateViewModel();
		CreateWorldModel();
		(WeaponModel as SourceViewModel)?.PlaySequence( Pickup );
	}

	int _roundsBeforeShot;

	public override void PrimaryAttack()
	{
		// The owning client's magazine can still show the unspent round while its shot plays.
		_roundsBeforeShot = Clip1;
		base.PrimaryAttack();
	}

	protected override void PresentPrimaryVolley( ShotEffect[] volley )
	{
		if ( HasPair && HasOwner ) PlayPairedVolley( volley, _roundsBeforeShot );
		else base.PresentPrimaryVolley( volley );
	}

	[Rpc.Broadcast( NetFlags.OwnerOnly )]
	void PlayPairedVolley( ShotEffect[] volley, int roundsBeforeShot )
	{
		_roundsBeforeShot = roundsBeforeShot;
		if ( !Application.IsDedicatedServer && Sounds.WeaponSound( this, FiringLeft ? "single_shot" : "double_shot" ) is { } sound )
			AttackSound = sound;
		foreach ( var shot in volley ) OnShootEffects( shot );
	}

	internal override string SelectAttackClip( WeaponClips clips )
	{
		if ( !HasPair ) return base.SelectAttackClip( clips );
		if ( RoundsBeforeShot <= 2 && clips.LastShotLeft is not null && clips.LastShot is not null )
			return FiringLeft ? clips.LastShotLeft : clips.LastShot;
		return FiringLeft == clips.PrimaryFiresRight ? clips.SecondaryFire : clips.Fire;
	}

	internal override string ViewMuzzleAttachment
	{
		get
		{
			if ( !HasPair ) return base.ViewMuzzleAttachment;
			var port = WorldMuzzleAttachment;
			if ( Setup.ViewModel?.Attachments.Get( port ) is not null ) return port;
			return FiringLeft ? "muzzle_flash2" : null;
		}
	}

	int RoundsBeforeShot => IsProxy && !HasOwner ? Clip1 + 1 : _roundsBeforeShot;
	bool FiringLeft => (RoundsBeforeShot & 1) != 0;
	internal override string WorldMuzzleAttachment => HasPair ? FiringLeft ? "muzzle_flash_l" : "muzzle_flash_r" : base.WorldMuzzleAttachment;
	internal override string WorldShellAttachment => HasPair ? FiringLeft ? "shell_l" : "shell_r" : base.WorldShellAttachment;
}

public sealed class DualPistols : Pistol { }
