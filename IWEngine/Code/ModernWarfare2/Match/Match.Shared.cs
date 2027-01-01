namespace IWEngine.ModernWarfare2;

// What the parts that all games share have to know about a match
public sealed partial class Match : IMatch
{
	IWMount IMatch.Game => Mount;
	bool IMatch.IsOn => IsRunning;
	bool IMatch.IsStill => IsFrozen;
	bool IMatch.ShowsKillcam => HasKillcam;
	bool IMatch.WantsToSkip => WantsToSkip;
	PlayerController IMatch.Me => Me;
	ISoldier IMatch.SoldierOf( PlayerController player ) => SoldierOf( player );
	ISoldier IMatch.FindSoldier( string id ) => Mount?.Soldiers.FirstOrDefault( x => x.Id == id );
	IGunInfo IMatch.FindGun( string id ) => Mount?.GetGun( id );
	FigureState IMatch.StateOf( PlayerController player, BaseCombatWeapon weapon ) => SoldierBody.StateOf( player, weapon );
	GunTracer IMatch.Tracer => Mount?.Guns.FirstOrDefault( x => x.Tracer is not null )?.Tracer;
	IReplayView IMatch.ShowGun( IGunInfo gun, ISoldier who, Guid holder ) => ReplayView.Create( Scene, (GunKind)gun, who, CamoOf( holder, gun.Id ) );
	IEnumerable<(Component, float)> IMatch.Loot() => Scene.GetAllComponents<Loot>().Select( x => ((Component)x, (float)x.Age) );

	int IMatch.Skill => (int)BotSkill;
	bool? IMatch.AreEnemies( Guid one, GameObject other ) => AreEnemies( one, other );
	Vector3? IMatch.PlaceToGo( BotSoldier bot ) => PlaceToGo( (EnemySoldier)bot );
	Vector3? IMatch.HoldPlaceOf( BotSoldier bot ) => Holding( (EnemySoldier)bot )?.WorldPosition;
	bool IMatch.Works( BotSoldier bot, bool fights ) => Works( (EnemySoldier)bot, fights );
	void IMatch.Lost( BotSoldier bot, GameObject attacker, DamageInfo how ) => Lost( (EnemySoldier)bot, attacker, how );

	IEnumerable<Sighting> IMatch.Watch() =>
		Scene.GetAllComponents<EnemySoldier>().Where( x => !x.IsGone ).Select( x => new Sighting( x.GameObject, x.Look, null, x.EyesAt, x.State, x.Gun?.Id ) )
			.Concat( Scene.GetAllComponents<Grenade>().Select( x => new Sighting( x.GameObject, null, x.ModelPath ) ) )
			.Concat( Scene.GetAllComponents<GunProjectile>().Select( x => new Sighting( x.GameObject, null, x.ModelPath ) ) );
}
