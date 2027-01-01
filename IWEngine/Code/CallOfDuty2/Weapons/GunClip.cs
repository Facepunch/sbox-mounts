using IWEngine.CallOfDuty2.Formats;

namespace IWEngine.CallOfDuty2;

/// <summary>What a first-person animation is for.</summary>
enum GunAction { Idle, EmptyIdle, Fire, LastShot, Rechamber, Reload, ReloadEmpty, ReloadStart, ReloadEnd, Raise, Drop, AimedFire, AimedLastShot, AimedRechamber, Pull, Melee, Switch, PutAway, TakeBack }

/// <param name="Name">The game's name for the animation.</param>
/// <param name="Length">How long the gun takes over it, which can be shorter than the animation is.</param>
sealed record GunClip( string Name, float Length, bool Loops )
{
	/// <summary>What the weapon files call them.</summary>
	static Dictionary<GunAction, string> Keys => new()
	{
		[GunAction.Idle] = "idleAnim",
		[GunAction.EmptyIdle] = "emptyIdleAnim",
		[GunAction.Fire] = "fireAnim",
		[GunAction.LastShot] = "lastShotAnim",
		[GunAction.Rechamber] = "rechamberAnim",
		[GunAction.Reload] = "reloadAnim",
		[GunAction.ReloadEmpty] = "reloadEmptyAnim",
		[GunAction.ReloadStart] = "reloadStartAnim",
		[GunAction.ReloadEnd] = "reloadEndAnim",
		[GunAction.Raise] = "raiseAnim",
		[GunAction.Drop] = "dropAnim",
		// Quickly, to have the hands free for a moment
		[GunAction.PutAway] = "quickDropAnim",
		[GunAction.TakeBack] = "quickRaiseAnim",
		[GunAction.AimedFire] = "adsFireAnim",
		[GunAction.AimedLastShot] = "adsLastShotAnim",
		[GunAction.AimedRechamber] = "adsRechamberAnim",
		[GunAction.Pull] = "holdFireAnim",
		[GunAction.Melee] = "meleeAnim",
		[GunAction.Switch] = "altRaiseAnim"
	};

	public static Dictionary<GunAction, GunClip> FindAll( GameMount host, WeaponFile weapon )
	{
		var clips = new Dictionary<GunAction, GunClip>();
		foreach ( var (action, key) in Keys )
		{
			if ( weapon[key] is not { } name || host.ReadAnimation( name ) is not { } animation ) continue;
			// The game runs these as fast as it takes to fit the gun's own times
			float length = action switch
			{
				GunAction.Rechamber or GunAction.AimedRechamber => weapon.RechamberTime,
				GunAction.Reload => weapon.ReloadTime,
				GunAction.ReloadEmpty => weapon.ReloadEmptyTime,
				GunAction.ReloadStart => weapon.ReloadStartTime,
				GunAction.ReloadEnd => weapon.ReloadEndTime,
				GunAction.Raise => weapon.RaiseTime,
				GunAction.Drop => weapon.DropTime,
				GunAction.PutAway => weapon.QuickDropTime,
				GunAction.TakeBack => weapon.QuickRaiseTime,
				GunAction.Melee => weapon.MeleeTime,
				GunAction.Pull => weapon.HoldTime,
				GunAction.Switch => weapon.Number( "altRaiseTime" ),
				_ => 0
			};
			clips[action] = new( animation.Name, MathF.Max( length > 0 ? length : animation.Duration, 0.03f ), action is GunAction.Idle or GunAction.EmptyIdle );
		}
		// Some have nothing better there than how they are held still
		if ( clips.TryGetValue( GunAction.AimedRechamber, out var aimed ) && clips.TryGetValue( GunAction.Idle, out var idle ) && aimed.Name == idle.Name ) clips.Remove( GunAction.AimedRechamber );
		return clips;
	}

	public float At( float time ) => Length > 0 ? Math.Clamp( time / Length, 0, 1 ) : 0;
}
