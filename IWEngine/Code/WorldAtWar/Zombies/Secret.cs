namespace IWEngine.WorldAtWar;

/// <summary>Something hidden in a map. Nothing on the screen gives it away.</summary>
[Hide]
public sealed class Secret : Component, IShop
{
	const float SinkTime = 5, SinkDepth = 10, ShotRoom = 3;

	internal SecretPlan Plan { get; set; }
	internal GameObject Body { get; set; }
	/// <summary>What has to be hit, from where it is.</summary>
	internal Vector3[][] Blocks { get; set; } = [];

	SoundHandle _loop;
	string _loops;
	float _sunk;

	static ZombiesMode Mode => ZombiesMode.Current;
	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	string IShop.Id => Plan?.Id;
	bool IShop.IsHidden => true;
	IEnumerable<Vector3> IShop.Counters => Plan is null or { Shot: true } ? [] : [WorldPosition];
	(string Title, int Cost, string Problem)? IShop.Offer( PlayerController player ) => Plan is { Shot: false } && Mode?.CanFind( Plan ) == true ? ("", 0, null) : null;
	bool IShop.Sell( PlayerController player ) => Mode?.Find( player, Plan, false ) == true;

	/// <summary>Whether a bullet goes through here.</summary>
	bool IsHitBy( Vector3 from, Vector3 to )
	{
		var box = Box;
		if ( box.Contains( to ) || box.Contains( from ) ) return true;
		var way = to - from;
		float enter = 0, leave = 1;
		for ( int i = 0; i < 3; i++ )
		{
			if ( MathF.Abs( way[i] ) < 0.0001f )
			{
				if ( from[i] < box.Mins[i] || from[i] > box.Maxs[i] ) return false;
				continue;
			}
			float a = (box.Mins[i] - from[i]) / way[i], b = (box.Maxs[i] - from[i]) / way[i];
			(enter, leave) = (MathF.Max( enter, MathF.Min( a, b ) ), MathF.Min( leave, MathF.Max( a, b ) ));
		}
		return enter <= leave;
	}

	internal BBox Box => Blocks.Length > 0 && Plan.Area is { } area ? BBox.FromPoints( Blocks.SelectMany( x => x ).Select( x => area.At.Position + x ) ).Grow( ShotRoom )
		: Body.IsValid() ? Body.GetBounds().Grow( ShotRoom ) : BBox.FromPositionAndSize( Plan.From, 20 );

	/// <summary>Someone fired a gun, on their own machine.</summary>
	internal static void Shoot( PlayerController player, Vector3 from, Vector3 to, bool upgraded )
	{
		if ( !player.IsValid() || Mode is not { } mode ) return;
		foreach ( var secret in player.Scene.GetAllComponents<Secret>() )
			if ( secret.Plan is { Shot: true } plan && mode.CanFind( plan ) && secret.IsHitBy( from, to ) ) ZombiesMode.Shoot( player, plan.Id, upgraded );
	}

	/// <summary>Something blew up, on the host.</summary>
	internal static void Blast( Scene scene, PlayerController player, Vector3 at, float radius )
	{
		if ( Mode is not { } mode ) return;
		foreach ( var secret in scene.GetAllComponents<Secret>().ToArray() )
			if ( secret.Plan is { Shot: true } plan && mode.CanFind( plan ) && secret.Box.ClosestPoint( at ).Distance( at ) < radius ) mode.Find( player, plan, false );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Mode is not { } mode ) return;
		int step = mode.StepOf( Plan.Id );
		if ( Plan.Kind == SecretKind.Treat && Body.IsValid() ) Body.Enabled = mode.CanFind( Plan );
		if ( Plan.Kind == SecretKind.Push && Body.IsValid() )
		{
			_sunk = step > 0 ? MathX.Approach( _sunk, 1, Time.Delta / SinkTime ) : 0;
			Body.WorldPosition = Plan.Shape.At.Position - Vector3.Up * (SinkDepth * _sunk);
		}
		if ( Application.IsDedicatedServer ) return;
		var loop = Plan.Kind switch
		{
			SecretKind.Phone => step switch { 0 => "phone_hook", 1 => "phone_dialtone", _ => null },
			SecretKind.Static => step > 0 && !mode.HearsAttic ? "static_loop" : null,
			SecretKind.Message => step == 0 ? "radio_static" : null,
			_ => null
		};
		if ( loop == _loops && (loop is null || _loop is { IsPlaying: true }) ) return;
		_loop?.Stop( 0.3f );
		_loops = loop;
		_loop = loop is null ? null : Sounds?.Play( loop, GameObject, WorldTransform.PointToLocal( Plan.From ) );
	}

	protected override void OnDestroy() => _loop?.Stop();
}

/// <summary>Things that a machine draws in, spins around and throws away.</summary>
[Hide]
public sealed class Floater : Component
{
	const string Glow = "misc/fx_zombie_powerup_on";
	const float ComeTime = 4, SlowStep = 0.4f, Faster = 0.1f, Higher = 15, LeaveTime = 5, GoneTime = 4.7f, Spread = 100;
	const int MostSteps = 500;

	internal PartPlan Plan { get; set; }
	internal GameObject Body { get; set; }
	internal Vector3[] Spots { get; set; }
	internal Vector3 End { get; set; }
	internal int Number { get; set; }

	readonly List<(Vector3 To, float Time)> _way = [];
	SoundHandle _loop;
	TimeSince _since;
	bool _flies, _left;

	static SoundLibrary Sounds => (Sandbox.Mounting.Directory.Get( GameMount.Id ) as GameMount)?.Sounds;

	void Prepare()
	{
		_way.Clear();
		int first = Number % Spots.Length, spot = first;
		_way.Add( (Spots[first], ComeTime) );
		float step = SlowStep, rise = 0, height = 0;
		for ( int i = 0; i < MostSteps; i++ )
		{
			if ( ++spot >= Spots.Length ) spot = 0;
			if ( spot == first ) (step, rise) = (step - Faster, Higher);
			height += rise;
			_way.Add( (Spots[spot] + Vector3.Up * height, MathF.Max( step, 0.05f )) );
			if ( step <= Faster + 0.001f && spot == 0 ) break;
		}
		_way.Add( (End + Vector3.Forward * Game.Random.Float( -Spread, Spread ), LeaveTime) );
	}

	protected override void OnUpdate()
	{
		if ( Plan is null || Spots is not { Length: > 0 } || !Body.IsValid() || ZombiesMode.Current is not { } mode ) return;
		bool flies = mode.StepOf( ZombiesMode.TrapSecret ) > 0;
		if ( flies != _flies )
		{
			(_flies, _since, _left) = (flies, 0, false);
			Body.Enabled = true;
			Body.WorldTransform = Plan.At;
			_loop?.Stop();
			_loop = null;
			if ( !flies ) return;
			Prepare();
			_loop = Sounds?.Play( "flytrap_loop", Body, Vector3.Zero );
			Sounds?.PlayAt( "flytrap_spin", Plan.At.Position );
			Effects.PlayOn( Scene, Glow, () => Body.IsValid() && Body.Enabled && _flies ? Body.WorldTransform.WithScale( 1 ) : null );
		}
		if ( !flies || !Body.Enabled ) return;
		float time = _since;
		var from = Plan.At.Position;
		for ( int i = 0; i < _way.Count; i++ )
		{
			var (to, length) = _way[i];
			bool last = i == _way.Count - 1;
			if ( last && !_left )
			{
				_left = true;
				Sounds?.PlayAt( "shoot_off", from );
			}
			if ( time < (last ? GoneTime : length) )
			{
				Body.WorldPosition = Vector3.Lerp( from, to, time / length );
				return;
			}
			time -= length;
			from = to;
		}
		Body.Enabled = false;
		_loop?.Stop( 0.2f );
	}

	protected override void OnDestroy() => _loop?.Stop();
}
