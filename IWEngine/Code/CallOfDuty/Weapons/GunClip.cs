using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

/// <summary>What a first-person animation is for.</summary>
enum GunAction { Idle, EmptyIdle, Fire, LastShot, Rechamber, Reload, ReloadEmpty, ReloadStart, ReloadEnd, Raise, Drop, AimedFire, AimedLastShot, AimedRechamber, Pull, Melee, Switch, Deploy, Deployed, Breakdown, PutAway, TakeBack }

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
		// To have the hands free for a moment
		[GunAction.PutAway] = "dropAnim",
		[GunAction.TakeBack] = "raiseAnim",
		[GunAction.AimedFire] = "adsFireAnim",
		[GunAction.AimedLastShot] = "adsLastShotAnim",
		[GunAction.AimedRechamber] = "adsRechamberAnim",
		[GunAction.Pull] = "holdFireAnim",
		[GunAction.Melee] = "meleeAnim",
		[GunAction.Switch] = "altRaiseAnim",
		[GunAction.Deploy] = "lmgDeployAnim",
		[GunAction.Deployed] = "lmgDeployedAnim",
		[GunAction.Breakdown] = "lmgBreakdownAnim"
	};

	public static Dictionary<GunAction, GunClip> FindAll( GameMount host, WeaponFile weapon )
	{
		var clips = new Dictionary<GunAction, GunClip>();
		foreach ( var (action, key) in Keys )
		{
			// Binoculars have the same with another name
			if ( (weapon[key] ?? weapon[key.Replace( "lmg", "ads" )]) is not { } name || host.ReadAnimation( name ) is not { } animation ) continue;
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
				GunAction.Deploy => weapon.AimInTime,
				GunAction.Breakdown => weapon.AimOutTime,
				_ => 0
			};
			clips[action] = new( animation.Name, MathF.Max( length > 0 ? length : animation.Duration, 0.03f ), action is GunAction.Idle or GunAction.EmptyIdle or GunAction.Deployed );
		}
		return clips;
	}

	public float At( float time ) => Length > 0 ? Math.Clamp( time / Length, 0, 1 ) : 0;
}
