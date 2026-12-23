namespace BlackOps2;

// What happens on a map by itself, when someone comes to the right place
public sealed partial class ZombiesMode
{
	const float EventStep = 0.05f;
	/// <summary>How far above the floor feet still count as on it.</summary>
	const float FootRoom = 8;

	TimeUntil _nextEvent;
	readonly Dictionary<string, TimeUntil> _breaking = [];

	internal bool HasMainPower => Map?.Layout.Switches is not { Length: > 0 } switches || switches.All( x => IsOn( x.Id ) );

	/// <summary>Which of a map's fogs is there, or null as long as nobody knows.</summary>
	internal static uint? FogBank( Scene scene ) => Get( scene ) is { IsMeGhost: true } ? GhostFog : Get( scene )?.Map is not { } map || MapKind.Find( map.Map ) is not { } kind ? null : Get( scene ).HasMainPower ? kind.PoweredFog ?? kind.Fog : kind.Fog;

	/// <summary>Whether it's too narrow or too steep somewhere to lie down.</summary>
	internal static bool MustGetUp( Vector3 at ) => Current?.Map?.Layout.NoProne.Any( x => x.Contains( at ) ) == true;

	void TendEvents()
	{
		if ( !_nextEvent || Map?.Layout is not { } layout ) return;
		_nextEvent = EventStep;
		var players = Alive( Scene ).ToArray();
		TendRides( players );
		TendBuilds( players );
		TendGhosts( players );
		TendTurbines();
		TendLocker();
		TendFountain( players );
		TendNuketown();
		foreach ( var floor in layout.Floors )
		{
			if ( floor.NeedsBlast || IsOpen( floor.Id ) ) continue;
			if ( _breaking.TryGetValue( floor.Id, out var left ) )
			{
				if ( !left ) continue;
				_breaking.Remove( floor.Id );
				Opened[floor.Id] = true;
			}
			else if ( players.Any( x => floor.Over.Contains( x.WorldPosition, FootRoom ) ) )
			{
				_breaking[floor.Id] = floor.Wait;
				Opened[WeakFloor.Shaking( floor.Id )] = true;
			}
		}
		foreach ( var pit in layout.Pits )
		{
			foreach ( var player in players.Where( x => pit.Contains( x.WorldPosition ) && !IsDown( x ) ) )
				((Component.IDamageable)player.GetComponent<Component.IDamageable>())?.OnDamage( new DamageInfo { Damage = 10000, Position = player.WorldPosition } );
			foreach ( var hunter in _horde.ToArray() )
				if ( hunter.Zombie.IsValid() && pit.Contains( hunter.Zombie.WorldPosition ) ) hunter.Zombie.Perish();
		}
	}
}
