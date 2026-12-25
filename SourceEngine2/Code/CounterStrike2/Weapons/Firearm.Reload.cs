using Sandbox;

namespace SourceEngine2.CounterStrike2;

public sealed partial class Firearm
{
	public struct MagazineReload
	{
		public float Duration { get; set; }
		public float Insert { get; set; }
		public float InsertEmpty { get; set; }
		public float Insert2 { get; set; }
		public float Insert2Empty { get; set; }

		internal readonly float InsertionTime( bool empty, bool second )
		{
			var dry = second ? Insert2Empty : InsertEmpty;
			return empty && dry > 0 ? dry : second ? Insert2 : Insert;
		}
	}

	[Property] public float ShellFinishTime { get; set; }
	[Property] public MagazineReload Magazine { get; set; }
	internal bool FrontMagazine => Magazine.Insert2 > 0;
	[Sync( SyncFlags.FromHost )] public bool FrontMagazineUsed { get; set; }

	int roundsBeforeReload;
	bool cancellingReload;

	[Sync( SyncFlags.FromHost ), Change( nameof( OnSilentChanged ) )]
	public bool SilentReload { get; private set; }
	internal const float SilentSpeed = 0.5f;
	internal float ReloadSpeed => SilentReload ? SilentSpeed : 1;

	TimeSince? reloadHeld;
	TimeUntil nextInsert, reloadEnd;
	bool requestedSilent, retiming;

	void CheckReloadInput()
	{
		// Send the rate change behind Reload on the same reliable channel, even when
		// the host's initial IsReloading snapshot hasn't reached the owner yet.
		if ( !Input.Down( "reload" ) ) reloadHeld = null;
		else if ( !reloadHeld.HasValue && (IsReloading || reloadEnd > 0 || CanReload()) ) reloadHeld = 0;

		bool silent = reloadHeld is { } held && held >= 0.2f;
		if ( requestedSilent == silent ) return;
		requestedSilent = silent;
		SetSilentReload( silent );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SetSilentReload( bool silent )
	{
		if ( silent == SilentReload || !IsActive || (!IsReloading && reloadEnd <= 0) ) return;
		SilentReload = silent;
	}

	void OnSilentChanged( bool previous, bool silent )
	{
		var scale = silent ? 1 / SilentSpeed : SilentSpeed;
		if ( reloadEnd > 0 )
		{
			reloadEnd = (float)reloadEnd * scale;
			if ( !IncrementalReloading ) SetNextFire( reloadEnd );
		}
		View?.SetSilentReload( silent );

		if ( !Networking.IsHost || !IsReloading ) return;

		// BaseCombatWeapon captures the delay when it starts waiting. Reschedule just
		// the outstanding insert without replaying the reload or spending another spare.
		if ( nextInsert <= 0 )
		{
			if ( IncrementalReloading ) ReloadTime *= scale;
			return;
		}

		var first = ReloadStartTime;
		var interval = ReloadTime;
		retiming = true;
		try
		{
			base.CancelReload();
			nextInsert = (float)nextInsert * scale;
			if ( IncrementalReloading ) ReloadStartTime = nextInsert;
			else ReloadTime = nextInsert;
			base.Reload();
		}
		finally
		{
			retiming = false;
			ReloadStartTime = first;
			ReloadTime = IncrementalReloading ? interval * scale : interval;
		}
	}

	protected override void OnReloadInserted()
	{
		nextInsert = ReloadTime;
		// The final pump still belongs to the quiet action even after the last shell is in.
		if ( SilentReload && (Clip1 == ClipMaxSize || Ammo1 == 0) )
			reloadEnd = ShellFinishTime / ReloadSpeed;
		base.OnReloadInserted();
	}

	protected override void OnReloadCancelled()
	{
		if ( retiming || (!Networking.IsHost && IsReloading) ) return;
		reloadEnd = 0;
		base.OnReloadCancelled();
	}

	// The default pickup donates bullets. Only a full magazine can become a spare.
	protected override bool OnAdding( BaseInventoryComponent inventory )
	{
		if ( Magazine.Duration <= 0 ) return base.OnAdding( inventory );

		foreach ( var held in inventory.Items )
		{
			if ( held == this || held is not Firearm gun || gun.PrimaryAmmoType != PrimaryAmmoType ) continue;
			if ( (Clip1 < 0 || Clip1 == ClipMaxSize) && inventory.GiveAmmo( PrimaryAmmoType, 1 ) > 0 )
				GameObject.Destroy();
			return false;
		}

		return true;
	}

	// Magazine-fed weapons spend one complete spare even when the discarded magazine still has rounds.
	protected override int TakeReserveAmmo( BaseAmmoResource type, int amount )
	{
		if ( Magazine.Duration <= 0 ) return base.TakeReserveAmmo( type, amount );
		return base.TakeReserveAmmo( type, 1 ) == 1 ? amount : 0;
	}

	protected override void OnReloadStarted()
	{
		if ( retiming ) return;
		predictedClip = null;
		cancellingReload = false;
		roundsBeforeReload = Clip1;
		if ( Magazine.Duration > 0 )
		{
			// The magazine locks in before the weapon is ready to fire.
			ReloadTime = Magazine.InsertionTime( Clip1 == 0, FrontMagazineUsed );
			reloadEnd = Magazine.Duration;
			SetNextFire( Magazine.Duration );
		}
		nextInsert = IncrementalReloading ? ReloadStartTime : ReloadTime;
		base.OnReloadStarted();
	}

	protected override void OnReloadFinished()
	{
		if ( retiming ) return;
		if ( Networking.IsHost && IncrementalReloading && SilentReload )
		{
			ReloadTime *= SilentSpeed;
			if ( reloadEnd <= 0 ) SilentReload = false;
		}
		cancellingReload = false;
		base.OnReloadFinished();
		if ( Networking.IsHost && FrontMagazine && Clip1 > roundsBeforeReload ) FrontMagazineUsed = true;
	}

	// The owner cancels before firing. Don't lose a tap while the host's reload flag catches up.
	public override void CancelReload()
	{
		if ( IsReloading && CanCancelReload && !Networking.IsHost && !IsProxy )
		{
			if ( cancellingReload ) return;
			cancellingReload = true;
		}
		base.CancelReload();
	}

	public override bool CanPrimaryAttack() => base.CanPrimaryAttack()
		|| (cancellingReload && IsReloading && NextPrimaryFire <= 0 && HasPrimaryAmmo());

	public override bool CanReload() => !silencer.HasValue && remaining == 0 && !hammer.HasValue && base.CanReload();
	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() && (!IsHeld || !UsesAmmo || Rounds > 0);
	public override bool HasSecondaryAmmo() => !Revolver || HasPrimaryAmmo();
}
