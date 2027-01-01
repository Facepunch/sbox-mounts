namespace IWEngine.WorldAtWar;

// The zip line and those who ride it
public sealed partial class ZombiesMode
{
	/// <summary>Nothing hurts riders, until a moment after they get off.</summary>
	const float RideSafety = 7;
	const float CageGap = 2;

	[Sync( SyncFlags.FromHost )] int ZipNumber { get; set; }
	/// <summary>Who stands where in the cage.</summary>
	[Sync( SyncFlags.FromHost )] NetDictionary<Guid, int> Riders { get; set; } = new();

	readonly Dictionary<Guid, TimeSince> _sinceCage = [];
	ZipLine _line;

	internal ZipState Zip { get => ZipState.Unpack( ZipNumber ); set => ZipNumber = value.Pack(); }

	void ResetZip()
	{
		Zip = default;
		Riders.Clear();
	}

	/// <summary>Give everyone in the cage the nearest place that's free, on the host.</summary>
	internal void Board( IEnumerable<PlayerController> players, Vector3[] spots )
	{
		Riders.Clear();
		var free = Enumerable.Range( 0, spots.Length ).ToList();
		foreach ( var player in players.ToArray() )
		{
			if ( free.Count == 0 ) return;
			int spot = free.MinBy( x => spots[x].WithZ( 0 ).Distance( player.WorldPosition.WithZ( 0 ) ) );
			free.Remove( spot );
			Riders[IdOf( player )] = spot;
			HealthOf( player ).Safe = RideSafety;
		}
	}

	internal void Leave()
	{
		foreach ( var player in Alive( Scene ).Where( x => Riders.ContainsKey( IdOf( x ) ) ) ) HealthOf( player ).Safe = 0;
		Riders.Clear();
	}

	/// <summary>The cage ran into someone, which only leaves them dizzy.</summary>
	internal void HitByCage( PlayerController player )
	{
		var who = IdOf( player );
		if ( Riders.ContainsKey( who ) || _sinceCage.TryGetValue( who, out var since ) && since < CageGap ) return;
		_sinceCage[who] = 0;
		Daze( player );
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void Daze( PlayerController player )
	{
		if ( Current is { } mode && player.IsValid() && !player.IsProxy ) mode._sight.Begin( TripSight.Daze );
	}

	/// <summary>Riders can look around and shoot, but not get off.</summary>
	void HoldRider( PlayerController me )
	{
		if ( Riders.Count == 0 || !Riders.TryGetValue( IdOf( me ), out int spot ) ) return;
		if ( !_line.IsValid() ) _line = Scene.GetAllComponents<ZipLine>().FirstOrDefault();
		if ( !_line.IsValid() || !_line.Carry( me, spot ) ) return;
		Input.AnalogMove = Vector3.Zero;
		foreach ( var key in new[] { "jump", "run", "duck", CrouchKey } ) Input.SetAction( key, false );
		_crouches = false;
		if ( me.GetComponent<SprintMove>() is { IsUsed: true, Stance: Stance.Crouched or Stance.Prone } move ) move.Show( Stance.Standing );
	}
}
