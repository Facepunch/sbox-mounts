namespace IWEngine.CallOfDuty;

// The tanks, cars and big guns that stand around on the maps of United Offensive. The host puts them there, with or without a match
public sealed partial class Match
{
	[Title( "Vehicles" ), Group( "Call of Duty" ), Order( -2 )]
	[ConVar( "cod.vehicles", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Whether the maps of United Offensive have their tanks, cars and big guns. Everyone can use them, and soldiers do too." )]
	public static bool HasVehicles { get; set; } = true;

	[Title( "Machine Guns" ), Group( "Call of Duty" ), Order( -2 )]
	[ConVar( "cod.machine_guns", ConVarFlags.Replicated | ConVarFlags.Server | ConVarFlags.GameSetting | ConVarFlags.Saved, Help = "Whether the MG42s that stand around in the maps are there. Everyone can use them, and soldiers do too." )]
	public static bool HasMachineGuns { get; set; } = true;

	const float TankWait = 10, CarWait = 5, TankPatience = 180, CarPatience = 90, SameSpot = 90, TakeOverTime = 10;

	/// <summary>What maps call them.</summary>
	internal const string MachineGun = "misc_mg42";

	/// <summary>A place where the map has one.</summary>
	sealed class Garage
	{
		public MapThing Thing;
		public VehicleKind Kind;
		public string Model;
		public Vehicle Vehicle;
		public TimeUntil Back = 0;
	}

	Garage[] _garages;
	string _garagesOf;

	void ClearVehicles()
	{
		foreach ( var seat in (_garages ?? []).Where( x => x.Vehicle.IsValid() ).SelectMany( x => x.Vehicle.Seats ).Where( x => x.IsValid() && x.IsOccupied ).ToArray() )
			if ( seat.GetOccupant() is { } player ) Unseat( player, seat );
		foreach ( var garage in _garages ?? [] ) if ( garage.Vehicle.IsValid() ) garage.Vehicle.GameObject.Destroy();
		_garages = null;
	}

	void TendVehicles()
	{
		if ( Scene.IsEditor || !Networking.IsHost ) return;
		if ( !HasVehicles && !HasMachineGuns || Map is not { } map || Mount is not { IsMounted: true, Vehicles.Length: > 0 } mount || Phase == MatchPhase.Off && Enabled )
		{
			if ( _garages is not null ) ClearVehicles();
			return;
		}
		var kinds = Phase == MatchPhase.Off ? MapFiller.UsualKinds : Rules.Kinds;
		var key = $"{map.Id}{string.Join( ',', kinds )}{HasVehicles}{HasMachineGuns}";
		if ( _garages is null || _garagesOf != key )
		{
			ClearVehicles();
			(_garagesOf, _garages) = (key, Garages( mount, map, kinds ));
		}
		foreach ( var garage in _garages )
		{
			if ( garage.Vehicle is { } there && there.IsValid() )
			{
				if ( !there.IsWreck && !garage.Kind.IsFixed && there.SinceUsed > (garage.Kind.IsTank ? TankPatience : CarPatience) && there.WorldPosition.Distance( garage.Thing.At.Position ) > 400 ) there.BlowUp( null, null );
				if ( !there.IsWreck ) garage.Back = garage.Kind.IsTank ? TankWait : CarWait;
				else if ( garage.Back ) there.GameObject.Destroy();
				continue;
			}
			if ( garage.Back ) Park( garage );
		}
	}

	static Garage[] Garages( GameMount mount, MapFiller map, string[] kinds )
	{
		var found = new List<Garage>();
		foreach ( var thing in map.Things.Where( x => x.Class == (HasVehicles ? "script_vehicle" : "") && x.Belongs( kinds ) ) )
		{
			if ( mount.GetVehicle( thing["vehicletype"]?.ToLowerInvariant() ) is not { } kind || found.Any( x => x.Thing.At.Position.Distance( thing.At.Position ) < SameSpot ) ) continue;
			bool winter = kind.WinterModel is not null && thing.Model?.Contains( "snow", StringComparison.OrdinalIgnoreCase ) == true;
			found.Add( new() { Thing = thing, Kind = kind, Model = winter ? kind.WinterModel : kind.Model } );
		}
		foreach ( var thing in map.Things.Where( x => HasMachineGuns && x.Class == MachineGun && x.Belongs( kinds ) ) )
			if ( mount.GetVehicle( thing["weaponinfo"] ) is { IsMounted: true } kind ) found.Add( new() { Thing = thing, Kind = kind, Model = kind.Model } );
		return found.ToArray();
	}

	static void Park( Garage garage )
	{
		garage.Back = CarWait;
		if ( GameObject.GetPrefab( $"{garage.Kind.FullPrefabPath[..^".prefab".Length]}{(garage.Model == garage.Kind.Model ? "" : "_winter")}.prefab" ) is not { } prefab ) return;
		var made = prefab.Clone( new Transform( garage.Thing.At.Position + Vector3.Up * (garage.Kind.IsFixed ? 0 : 4), garage.Thing.At.Rotation ) );
		if ( made.GetComponent<Vehicle>() is not { } vehicle )
		{
			made.Destroy();
			return;
		}
		(vehicle.StaysFor, vehicle.IsAnchored) = (garage.Kind.IsTank ? TankWait : CarWait, true);
		if ( garage.Kind.IsMounted )
		{
			float arc( string name ) => Formats.GameWorld.Number( garage.Thing[name] );
			vehicle.Arcs = new( arc( "leftarc" ), arc( "rightarc" ), arc( "toparc" ), arc( "bottomarc" ) );
			// It stands on a wall or in a window, and would slide off
			vehicle.Body.MotionEnabled = false;
		}
		if ( IsRunning ) vehicle.Owner = garage.Kind.Team;
		made.NetworkSpawn();
		garage.Vehicle = vehicle;
	}

	/// <summary>Whether someone may get in. On every computer.</summary>
	internal bool CanDrive( GameObject person, Vehicle vehicle ) => FighterOf( person ) is var id && !Scene.GetAllComponents<Goal>().Any( x => x.Carrier == id && id != Guid.Empty );

	/// <summary>Whether what someone does can harm a vehicle.</summary>
	internal bool CanHurt( GameObject attacker, Vehicle vehicle )
	{
		var id = FighterOf( attacker );
		if ( !IsTeams || FriendlyFire || id == Guid.Empty ) return true;
		var inside = vehicle.People.Select( FighterOf ).Where( x => x != Guid.Empty ).ToArray();
		if ( inside.Contains( id ) ) return true;
		return inside.Length > 0 ? inside.All( x => TeamOf( x ) != TeamOf( id ) ) : Rules.SharesVehicles || vehicle.Owner != TeamOf( id );
	}

	/// <summary>An enemy's vehicle has to be won over first, in those matches where they belong to somebody.</summary>
	/// <returns>Whether it can go already.</returns>
	internal bool TakesOver( Vehicle vehicle, GameObject driver, ref float share )
	{
		if ( !IsTeams || Rules.SharesVehicles || vehicle.Owner == Team.None ) return true;
		var team = TeamOf( FighterOf( driver ) );
		if ( team == vehicle.Owner || team == Team.None )
		{
			share = 0;
			return true;
		}
		share += Time.Delta / TakeOverTime;
		if ( share < 1 ) return false;
		(vehicle.Owner, share) = (team, 0);
		return true;
	}
}
