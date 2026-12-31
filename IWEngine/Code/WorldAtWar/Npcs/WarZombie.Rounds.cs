namespace IWEngine.WorldAtWar;

// Being one of a horde, on the host
public sealed partial class WarZombie
{
	int _round, _pace = -1;
	bool _digs = true, _counted;

	/// <summary>It belongs to the rounds, and always knows where everyone is.</summary>
	bool Hunts => _round > 0;
	float Stride => _gait?.Speed ?? 0;
	internal bool IsDying => Dying || Health <= 0;

	/// <param name="pace">0 walks, 1 runs and 2 sprints.</param>
	/// <param name="digs">It comes out of the ground, and doesn't just walk up.</param>
	internal void Join( int round, int pace, bool digs ) => (_round, _pace, _digs) = (round, pace, digs);

	static int PaceOf( ZombieClip gait ) => gait.Name.Contains( "sprint" ) || gait.Name.Contains( "climbout" ) ? 2 : gait.Name.Contains( "run" ) ? 1 : 0;

	void Muster()
	{
		if ( !Hunts ) return;
		Health = MaxHealth = _ownHealth > 0 ? _ownHealth : RoundRules.Health( _round );
		ChooseGait();
		if ( !_digs ) _rise = null;
		else if ( Rises.Count > 0 ) _rise = Game.Random.FromArray( Rises.GroupBy( x => Math.Abs( PaceOf( x ) - _pace ) ).MinBy( x => x.Key ).ToArray() );
	}

	void ChooseGait()
	{
		if ( Gaits.Count == 0 ) return;
		// The nearest that this one can do
		_gait = Game.Random.FromArray( Gaits.GroupBy( x => Math.Abs( PaceOf( x ) - _pace ) ).MinBy( x => x.Key ).ToArray() );
		if ( Movement.IsValid() ) Movement.WalkSpeed = Movement.RunSpeed = _gait.Speed;
	}

	/// <summary>The last one of a round doesn't let anyone wait.</summary>
	internal void Hurry()
	{
		if ( _pace == 2 || IsHound || IsRising || IsCrawling ) return;
		_pace = 2;
		ChooseGait();
	}

	/// <summary>Die of a nuke.</summary>
	internal void Perish()
	{
		// Their heads pop
		Lose( Gibs.Head, Vector3.Up, null );
		((IDamageable)this).OnDamage( new DamageInfo { Damage = Health + 1, Position = EyePosition } );
	}

	/// <summary>Pay for the kill right when it happens: the engine only reports a death after its animation.</summary>
	void CountKill( IDamageable.DeathEvent death )
	{
		if ( _counted ) return;
		_counted = true;
		ZombiesMode.Current?.Score( this, death.Instigator, death.DamageInfo.Tags, true, death.DamageInfo.Weapon );
	}

	/// <summary>Where the prefab of a kind of zombie is.</summary>
	internal static string PrefabOf( string kind ) => $"mount://{GameMount.Id}/entities/npcs/{kind}.prefab";

	static readonly List<object> _prepared = [];

	/// <summary>Load everything that a kind of zombie needs, so that the first ones don't come late.</summary>
	/// <param name="more">Keep what was loaded before.</param>
	internal static async Task Prepare( string kind, bool more = false )
	{
		if ( GameObject.GetPrefab( PrefabOf( kind ) )?.GetComponent<WarZombie>( true ) is not { } zombie ) return;
		if ( !more ) _prepared.Clear();
		_prepared.Add( await ClipGraph.LoadPreparedAsync( zombie.AnimationGraph ) );
		foreach ( var look in zombie.Bodies.Concat( zombie.Heads ).ToArray() ) _prepared.Add( await PreparedModel.LoadAsync( look ) );
		if ( Host is not { } mount ) return;
		if ( zombie.IsHound )
		{
			foreach ( var effect in new[] { FireTrail, AshTrail, HoundEyes, HoundBurst } ) mount.Pictures?.Prepare( effect );
			return;
		}
		foreach ( var body in zombie.Bodies.ToArray() ) await mount.GetGibs( body );
	}
}
