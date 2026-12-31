namespace IWEngine;

// What the shared parts have to know about a game, its guns, its soldiers and its matches

/// <summary>Whom a soldier fights for.</summary>
public enum Team { None, Allies, Axis }

/// <summary>One of a game's soldiers that players can be.</summary>
interface ISoldier
{
	string Id { get; }
	string ModelPath { get; }
	Team Team { get; }
	/// <summary>Whose language he speaks.</summary>
	string Nation { get; }
	/// <summary>The arms he sees himself with.</summary>
	string HandsPath { get; }
}

/// <summary>What bots have to know about a gun, with times in seconds.</summary>
/// <param name="Likes">How far from an enemy it's at its best.</param>
/// <param name="Reach">How far away nobody would shoot at anyone with it.</param>
readonly record struct GunNumbers( int ClipSize, bool Segmented, float ReloadTime, float ReloadEmptyTime, float ReloadStartTime, float ReloadEndTime, float FireTime, float RechamberTime, float MeleeTime, float MeleeDamage, float AimSpread, int Pellets, float ThrowSpeed, float Likes, float Reach = float.MaxValue );

/// <summary>What a game puts in the middle of the screen: a picture there, and one at each side of it, with sizes for a screen that is 480 high.</summary>
readonly record struct Reticle( string Center, float CenterSize, string Side, float SideSize, float Gap );

/// <summary>One of a game's guns or grenades.</summary>
interface IGunInfo
{
	string Id { get; }
	Hold Hold { get; }
	bool IsGrenade { get; }
	bool Launches { get; }
	GunNumbers Numbers { get; }
	Reticle Reticle { get; }
	/// <summary>It goes on for as long as the trigger is held.</summary>
	bool IsAutomatic { get; }
	/// <summary>Every shot has to be loaded by hand.</summary>
	bool IsBolt { get; }
	/// <summary>How fast someone is who carries it, next to what's usual.</summary>
	float MoveScale { get; }
	/// <summary>The effect that others see when it shoots.</summary>
	string WorldFlash { get; }
	/// <summary>How long that has to be seen at least, for those that would be over within a frame.</summary>
	float FlashTime => 0;
	/// <summary>The empty case that others see it throw out.</summary>
	string WorldShell { get; }
	/// <summary>Whether it has a flash of its own, or should have none.</summary>
	bool HidesFlash { get; }
	Transform WorldMuzzle { get; }
	Task<Model> LoadWorldAsync();
}

/// <summary>A gun that someone holds.</summary>
interface IHeldGun
{
	IGunInfo Info { get; }
	bool IsAimed { get; }
}

/// <summary>Someone or something that a replay has to remember.</summary>
/// <param name="Look">Which soldier it is, or null for things.</param>
/// <param name="Model">What a thing looks like.</param>
readonly record struct Sighting( GameObject Thing, string Look, string Model = null, Vector3 Eye = default, FigureState State = default, string Gun = null );

/// <summary>The gun in front of the eyes in a replay.</summary>
interface IReplayView
{
	IGunInfo Info { get; }
	void Update( in FigureState state );
	void Place( CameraComponent camera );
	/// <summary>How much can be seen with it.</summary>
	float Zoom( float usual );
	void Shoot();
	void Strike();
	void Remove();
	/// <summary>Whether it makes that sound or effect by itself.</summary>
	bool MakesSound( string name );
	bool MakesEffect( string name );
}

/// <summary>A game's matches.</summary>
interface IMatch
{
	IWMount Game { get; }
	bool IsOn { get; }
	/// <summary>Nobody can do anything for now.</summary>
	bool IsStill { get; }
	bool ShowsKillcam { get; }
	/// <summary>Whether the key to skip a replay is down.</summary>
	bool WantsToSkip { get; }
	/// <summary>The player at this computer.</summary>
	PlayerController Me { get; }
	ISoldier SoldierOf( PlayerController player );
	ISoldier FindSoldier( string id );
	IGunInfo FindGun( string id );
	FigureState StateOf( PlayerController player, BaseCombatWeapon weapon );
	/// <summary>How well bots fight: 0 is easy, 1 like people and 2 hard.</summary>
	int Skill { get; }
	/// <summary>Whether someone in the match fights someone else, or null when they aren't both in it.</summary>
	bool? AreEnemies( Guid one, GameObject other );
	Vector3? PlaceToGo( BotSoldier bot );
	/// <summary>What a bot takes by standing there, or null.</summary>
	Vector3? HoldPlaceOf( BotSoldier bot );
	/// <summary>Whether a bot has his hands full.</summary>
	bool Works( BotSoldier bot, bool fights );
	void Lost( BotSoldier bot, GameObject attacker, DamageInfo how );
	/// <summary>Everything that moves, besides players.</summary>
	IEnumerable<Sighting> Watch();
	/// <summary>What lies around, and for how long.</summary>
	IEnumerable<(Component Thing, float Age)> Loot();
	IReplayView ShowGun( IGunInfo gun, ISoldier who, Guid holder );
	/// <summary>What bullets look like on their way.</summary>
	GunTracer Tracer { get; }
}
