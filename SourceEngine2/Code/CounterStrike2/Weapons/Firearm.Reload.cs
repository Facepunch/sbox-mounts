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
		public float SilentInsert { get; set; }
		public float SilentInsert2 { get; set; }

		internal readonly float InsertionTime( bool empty, bool second )
		{
			var dry = second ? Insert2Empty : InsertEmpty;
			return empty && dry > 0 ? dry : second ? Insert2 : Insert;
		}
	}

	[Property] public float ShellInterval { get; set; }
	[Property] public int QuietShellCount { get; set; }
	[Property] public float ShellFinishTime { get; set; }
	[Property] public MagazineReload Magazine { get; set; }
	internal bool FrontMagazine => Magazine.Insert2 > 0;
	[Sync( SyncFlags.FromHost )] public bool FrontMagazineUsed { get; set; }

	// BaseCombatWeapon captures the target when rescheduling the outstanding insert.
	// Releasing Reload speeds up the same take without granting another set of shells.
	protected override int ReloadFillTarget => retiming && QuietShellCount > 0
		? System.Math.Min( base.ReloadFillTarget, roundsBeforeReload + QuietShellCount ) : base.ReloadFillTarget;

	int roundsBeforeReload;
	bool cancellingReload;

	public bool SilentReload { get; private set; }
	internal const float SilentSpeed = 0.5f;
	internal float ReloadSpeed => SilentReload ? SilentSpeed : 1;

	[ConVar( "cs2_weapon_stealth_reload_toggle", ConVarFlags.Saved,
		Help = "Keep reloading quietly after releasing Reload. Tap Reload again to resume normal speed." )]
	static bool ToggleSilentReload { get; set; }

	TimeSince? reloadHeld;
	TimeUntil nextInsert, reloadEnd;
	float loopDelay;
	bool requestedSilent, retiming;

	// A full magazine still has a reload outro. Don't start an inspection over it.
	protected override bool IsReloadActionActive => IsReloading || reloadEnd > 0;

	void CheckReloadInput()
	{
		// Only the press that started the reload can make it quiet.
		bool pressed = Input.Pressed( "reload" );
		if ( pressed ) reloadHeld = !IsReloadActionActive && CanReload() ? 0 : null;
		else if ( !Input.Down( "reload" ) ) reloadHeld = null;

		bool silent = reloadHeld is { } held ? held > 0.25f : ToggleSilentReload && requestedSilent && !pressed;
		if ( requestedSilent == silent ) return;
		requestedSilent = silent;
		SetSilentReload( silent );
	}

	[Rpc.Host( NetFlags.OwnerOnly )]
	void SetSilentReload( bool silent )
	{
		if ( silent == SilentReload || !IsActive || !IsReloading ) return;
		ApplySilentReload( silent );
	}

	// Each change retimes the remaining action. A snapshot can skip a short quiet interval.
	[Rpc.Broadcast( NetFlags.HostOnly | NetFlags.Reliable )]
	void ApplySilentReload( bool silent )
	{
		if ( silent == SilentReload ) return;
		SilentReload = silent;
		if ( !silent && !IsReloading )
		{
			requestedSilent = false;
			reloadHeld = null;
		}
		var scale = silent ? 1 / SilentSpeed : SilentSpeed;
		if ( reloadEnd > 0 )
		{
			reloadEnd = (float)reloadEnd * scale;
			if ( !IncrementalReloading ) SetNextFire( reloadEnd );
		}
		View?.SetSilentReload( silent );

		if ( !Networking.IsHost || !IsReloading || nextInsert <= 0 ) return;

		// BaseCombatWeapon captures the delay when it starts waiting. Reschedule just
		// the outstanding insert without replaying the reload or spending another spare.
		var first = ReloadStartTime;
		var interval = ReloadTime;
		retiming = true;
		try
		{
			base.CancelReload();
			// Enter the quiet clip at the current elapsed time. Going back to full
			// speed instead scales the time still left on that clip.
			var quietInsert = FrontMagazineUsed ? Magazine.SilentInsert2 : Magazine.SilentInsert;
			if ( silent && (IncrementalReloading || quietInsert > 0) )
				nextInsert += IncrementalReloading ? first / SilentSpeed - first : quietInsert - interval;
			else
				nextInsert = (float)nextInsert * scale;
			if ( silent && QuietShellCount > 0 )
				reloadEnd = nextInsert + (ShellFinishTime + (QuietShellCount - 1) * ShellInterval) / SilentSpeed;
			if ( IncrementalReloading ) ReloadStartTime = nextInsert;
			else ReloadTime = nextInsert;
			base.Reload();
		}
		finally
		{
			retiming = false;
			ReloadStartTime = first;
			ReloadTime = interval;
		}
	}

	protected override void OnReloadInserted()
	{
		if ( Networking.IsHost && IncrementalReloading )
		{
			// A fixed take keeps running between ammo events. A loop restarts
			// with each insert, so its delay starts on the actual insert frame.
			if ( QuietShellCount > 0 && reloadEnd > 0 )
				nextInsert += ShellInterval / ReloadSpeed;
			else
				nextInsert = loopDelay / ReloadSpeed;

			ReloadTime = System.MathF.Max( 0, nextInsert );
		}
		// The final pump still belongs to the quiet action even after the last shell is in.
		if ( SilentReload && QuietShellCount == 0 && (Clip1 == ClipMaxSize || Ammo1 == 0) )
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
		if ( IncrementalReloading ) loopDelay = ReloadTime;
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
		if ( Networking.IsHost && IncrementalReloading )
		{
			ReloadTime = loopDelay;
			if ( SilentReload && reloadEnd <= 0 ) ApplySilentReload( false );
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

	public override bool CanReload() => (retiming || reloadEnd <= 0) && !silencer.HasValue && remaining == 0 && !hammer.HasValue && base.CanReload();
	public override bool HasPrimaryAmmo() => base.HasPrimaryAmmo() && (!IsHeld || !UsesAmmo || Rounds > 0);
	public override bool HasSecondaryAmmo() => !Revolver || HasPrimaryAmmo();
}
