namespace IWEngine.ModernWarfare2;

// What a spy plane shows on the map
public sealed partial class Match
{
	const float SweepTime = 4;
	const int MostRadars = 2;

	/// <summary>Everyone there is on this computer, with where they look.</summary>
	IEnumerable<(GameObject Thing, Guid Id, Vector3 At, float Looks)> Everybody() => Alive( Scene ).Select( x => (x.GameObject, IdOf( x ), x.WorldPosition, x.EyeAngles.yaw) )
		.Concat( Scene.GetAllComponents<EnemySoldier>().Where( x => !x.IsGone && x.Fighter != Guid.Empty ).Select( x => (x.GameObject, x.Fighter, x.WorldPosition, x.State.Eyes.yaw) ) );

	/// <summary>Everyone whose heart can be heard, on this computer. Ninjas make no sound.</summary>
	internal static IEnumerable<(GameObject Thing, bool IsFoe)> Hearts( Scene scene )
	{
		var match = IsRunning ? Current : null;
		foreach ( var player in Alive( scene ) )
			if ( IdOf( player ) != MyId && match?.Has( IdOf( player ), Perks.Ninja ) != true ) yield return (player.GameObject, match?.AreFoes( IdOf( player ), MyId ) ?? true);
		foreach ( var npc in scene.GetAllComponents<Sandbox.Npcs.BaseNpc>() )
		{
			if ( npc is EnemySoldier { IsGone: true } || !Sandbox.Npcs.BaseNpc.IsLiveTarget( npc.GameObject ) ) continue;
			var fighter = npc is EnemySoldier soldier ? soldier.Fighter : Guid.Empty;
			if ( match is null || fighter == Guid.Empty ) yield return (npc.GameObject, true);
			else if ( !match.Has( fighter, Perks.Ninja ) ) yield return (npc.GameObject, match.AreFoes( fighter, MyId ));
		}
	}
	bool IsPinged( GameObject thing ) => _shots.TryGetValue( thing, out var since ) && since < PingTime;

	/// <summary>Where everyone was when the line last went over them.</summary>
	readonly Dictionary<Guid, (Vector3 At, RealTimeSince Since)> _swept = [];
	float _sweep;

	/// <summary>A line goes over the map again and again, and shows whoever isn't hidden from it. With another plane it's faster.</summary>
	/// <param name="spotOf">Where a place is on the screen, from the middle of the map.</param>
	void DrawSweep( Painter hud, Rect frame, Func<Vector3, Vector2> spotOf )
	{
		int planes = Math.Min( RadarsOf( MyId ), MostRadars );
		if ( planes == 0 )
		{
			_swept.Clear();
			_sweep = 0;
			return;
		}
		float before = _sweep, half = frame.Width / 2, now = before + Time.Delta / SweepTime * planes;
		_sweep = now % 1;
		foreach ( var (_, id, at, _) in Everybody() )
		{
			if ( id == MyId || !AreFoes( id, MyId ) || Has( id, Perks.ColdBlooded ) ) continue;
			float share = Math.Clamp( (spotOf( at ).x + half) / frame.Width, 0, 1 );
			if ( before == 0 || share >= before && share < now || now > 1 && share < now - 1 ) _swept[id] = (at, 0);
		}
		foreach ( var (at, since) in _swept.Values )
		{
			if ( since > SweepTime / planes ) continue;
			var spot = frame.Center + spotOf( at );
			float size = 5 * Unit;
			Picture( hud, "compassping_enemy", new Rect( spot.x - size, spot.y - size, size * 2, size * 2 ), Color.White.WithAlpha( MathF.Min( 1, 1.4f - since * planes / SweepTime ) ) );
		}
		Picture( hud, "compass_radarline", new Rect( frame.Left + _sweep * frame.Width - 14 * Unit, frame.Top, 14 * Unit, frame.Height ), Color.White.WithAlpha( 0.6f ) );
	}

	/// <summary>The planes and helicopters that someone can see on their map, with their pictures.</summary>
	IEnumerable<(string Picture, Vector3 At, float? Turned, float Size)> CraftOnMap()
	{
		foreach ( var craft in Scene.GetAllComponents<SupportCraft>().Where( x => x.IsUp ) )
			if ( craft.MapPicture( !AreFoes( craft.Owner, MyId ) ) is { } picture ) yield return (picture, craft.WorldPosition, craft.TurnsOnMap ? craft.WorldRotation.Yaw() : null, craft.SizeOnMap);
		foreach ( var plane in Scene.GetAllComponents<StrikePlane>().Where( x => x.IsFlying && x.Kind != Streak.Stealth ) ) yield return ("compass_objpoint_airstrike_friendly", plane.WorldPosition, plane.WorldRotation.Yaw(), 20);
		foreach ( var crate in Scene.GetAllComponents<SupplyCrate>().Where( x => !AreFoes( x.Owner, MyId ) ) ) yield return ("compass_objpoint_ammo_friendly", crate.WorldPosition, null, 12);
	}
}
