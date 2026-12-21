using System;

namespace Source1.R5;

/// <summary>
/// Lightweight per-frame scene component cache shared by Apex Doors, Jump Pads, Gravity Cannons,
/// Portals, Tridents, Ziplines, and Loot systems so massive BR maps avoid hundreds of redundant
/// <c>Scene.GetAllComponents&lt;T&gt;()</c> tree walks every frame.
/// </summary>
internal static class ApexSceneCache
{
	private static Scene _playersScene;
	private static float _playersTime = -1f;
	private static readonly List<PlayerController> _players = [];

	private static Scene _tridentsScene;
	private static float _tridentsTime = -1f;
	private static readonly List<ApexTridentVehicle> _tridents = [];

	public static IReadOnlyList<PlayerController> GetPlayers( Scene scene )
	{
		if ( !scene.IsValid() ) return Array.Empty<PlayerController>();
		var now = Time.Now;
		if ( !ReferenceEquals( _playersScene, scene ) || _playersTime != now )
		{
			_playersScene = scene;
			_playersTime = now;
			_players.Clear();
			foreach ( var p in scene.GetAllComponents<PlayerController>() )
			{
				if ( p.IsValid() )
					_players.Add( p );
			}
		}
		return _players;
	}

	public static PlayerController GetLocalPlayer( Scene scene )
	{
		var list = GetPlayers( scene );
		for ( var i = 0; i < list.Count; i++ )
		{
			var p = list[i];
			if ( p.IsValid() && !p.IsProxy )
				return p;
		}
		return null;
	}

	public static IReadOnlyList<ApexTridentVehicle> GetTridents( Scene scene )
	{
		if ( !scene.IsValid() ) return Array.Empty<ApexTridentVehicle>();
		var now = Time.Now;
		if ( !ReferenceEquals( _tridentsScene, scene ) || _tridentsTime != now )
		{
			_tridentsScene = scene;
			_tridentsTime = now;
			_tridents.Clear();
			foreach ( var v in scene.GetAllComponents<ApexTridentVehicle>() )
			{
				if ( v.IsValid() )
					_tridents.Add( v );
			}
		}
		return _tridents;
	}

	public static void Clear()
	{
		_playersScene = null;
		_playersTime = -1f;
		_players.Clear();
		_tridentsScene = null;
		_tridentsTime = -1f;
		_tridents.Clear();
	}
}
