namespace IWEngine;

/// <summary>Which of the games has a match right now. That one decides about players, whatever the others are set to.</summary>
static class RunningMatches
{
	static readonly Dictionary<Type, Func<bool>> _games = [];

	public static void Add( Type game, Func<bool> hasMatch ) => _games[game] = hasMatch;
	public static bool IsElsewhere( Type game ) => _games.Any( x => x.Key != game && x.Value() );
}

/// <summary>Lets players walk, crouch and crawl like in a game and look like its soldiers, when a server wants that.</summary>
/// <typeparam name="TSystem">The game's own one of these.</typeparam>
[Hide]
public abstract class PlayerSystem<TSystem, TMove, TBody> : GameObjectSystem<TSystem> where TSystem : GameObjectSystem where TMove : PlayerMove, new() where TBody : PlayerBody, new()
{
	/// <summary>Whether there is a match of this game.</summary>
	private protected abstract bool HasMatch { get; }
	private protected abstract bool MovesNow { get; }
	private protected abstract bool LooksNow { get; }

	private protected PlayerSystem( Scene scene ) : base( scene )
	{
		RunningMatches.Add( typeof( TSystem ), () => HasMatch );
		Listen( Stage.StartFixedUpdate, 0, Attach, "IW engine players" );
	}

	/// <summary>The same things of other games, which would otherwise take over from Sandbox's own.</summary>
	static string[] OtherMoves => ["SoldierMove", "SprintMove"];
	static string[] OtherBodies => ["SoldierBody", "SurvivorBody"];
	readonly HashSet<Component> _others = [];

	/// <summary>Turn off how players move and look in other games for as long as this one decides about that.</summary>
	void HoldOthers()
	{
		bool moves = HasMatch, bodies = moves || LooksNow && !RunningMatches.IsElsewhere( typeof( TSystem ) );
		bool held( Component x ) => x is not (TMove or TBody) && (moves && OtherMoves.Contains( x.GetType().Name ) || bodies && OtherBodies.Contains( x.GetType().Name ));
		if ( bodies )
			foreach ( var other in Scene.GetAllComponents<PlayerController>().SelectMany( x => x.GetComponents<Component>() ).Where( held ).ToArray() )
			{
				other.Enabled = false;
				_others.Add( other );
			}
		foreach ( var other in _others.Where( x => !x.IsValid() || !held( x ) ).ToArray() )
		{
			_others.Remove( other );
			if ( other.IsValid() ) other.Enabled = true;
		}
	}

	void Attach()
	{
		if ( Scene.IsEditor ) return;
		HoldOthers();
		if ( RunningMatches.IsElsewhere( typeof( TSystem ) ) ) return;
		if ( MovesNow )
			foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() ) Find( player );
		if ( !LooksNow || Application.IsDedicatedServer ) return;
		foreach ( var player in Scene.GetAllComponents<PlayerController>().ToArray() )
			if ( player.GetComponent<TBody>( true ) is null ) player.AddComponent<TBody>().Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
	}

	/// <summary>Every computer has its own of these for each player, so nothing about them is saved or sent.</summary>
	private protected static TMove Find( PlayerController player )
	{
		if ( player.GetComponent<TMove>( true ) is { } known ) return known;
		var move = player.AddComponent<TMove>( false );
		move.Flags |= ComponentFlags.NotSaved | ComponentFlags.NotNetworked | ComponentFlags.Hidden;
		move.Enabled = true;
		return move;
	}
}
