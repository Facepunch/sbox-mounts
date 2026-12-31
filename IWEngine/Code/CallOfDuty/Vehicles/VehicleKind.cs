using IWEngine.CallOfDuty.Formats;

namespace IWEngine.CallOfDuty;

enum SeatKind { Driver, Gunner, Passenger }

/// <summary>One of the tanks, cars and guns of United Offensive that people can use.</summary>
sealed class VehicleKind
{
	const string Folder = "vehicles/";

	/// <summary>The game's name for it, such as "shermantank_mp".</summary>
	public string Id { get; private init; }
	public string Title { get; private init; }
	/// <summary>Who has them.</summary>
	public Team Team { get; private init; }
	/// <summary>What it looks like, also in winter, and what's left of it.</summary>
	public string Model { get; private init; }
	public string WinterModel { get; private init; }
	public string Wreck { get; private init; }
	public VehicleFile File { get; private init; }
	/// <summary>The driver's big gun, the one next to it, and the one on top. Those that it doesn't have are null.</summary>
	public WeaponFile MainGun { get; private init; }
	public WeaponFile SideGun { get; private init; }
	public WeaponFile TopGun { get; private init; }

	public bool IsTank => File.HasTreads;
	public bool IsFixed => File.IsFixed;
	public string PrefabPath => $"vehicles/{Id}";
	public string FullPrefabPath => $"mount://{GameMount.Id}/{PrefabPath}.prefab";

	static VehicleKind[] Known =>
	[
		new() { Id = "shermantank_mp", Title = "Sherman", Team = Team.Allies, Model = "mp_vehicle_sherman", WinterModel = "mp_vehicle_sherman_snow", Wreck = "mp_vehicle_sherman_destroyed" },
		new() { Id = "t34_mp", Title = "T-34", Team = Team.Allies, Model = "mp_vehicle_t34", Wreck = "mp_vehicle_t34_destroyed" },
		new() { Id = "su152_mp", Title = "SU-152", Team = Team.Allies, Model = "v_rs_lnd_su152", Wreck = "v_rs_lnd_su152_d" },
		new() { Id = "panzeriv_mp", Title = "Panzer IV", Team = Team.Axis, Model = "mp_vehicle_panzeriv", WinterModel = "mp_vehicle_panzeriv_snow", Wreck = "mp_vehicle_panzeriv_damaged" },
		new() { Id = "elefant_mp", Title = "Elefant", Team = Team.Axis, Model = "v_ge_lnd_elefant", Wreck = "v_ge_lnd_elefant(d)" },
		new() { Id = "willyjeep_mp", Title = "Willys Jeep", Team = Team.Allies, Model = "mp_v_us_lnd_willysjeep", WinterModel = "mp_v_us_lnd_willysjeep_snow", Wreck = "v_us_lnd_willysjeep_d" },
		new() { Id = "gaz67b_mp", Title = "GAZ-67B", Team = Team.Allies, Model = "mp_vehicle_gaz67b", Wreck = "mp_vehicle_gaz67b_damaged" },
		new() { Id = "horch_mp", Title = "Horch 1a", Team = Team.Axis, Model = "mp_vehicle_horch1a", Wreck = "mp_vehicle_horch1a_damaged" },
		new() { Id = "flak88_mp", Title = "Flak 88", Team = Team.None, Model = "mp_artillery_flak88", WinterModel = "mp_artillery_flak88_snow", Wreck = "mp_artillery_flak88_d" }
	];

	static readonly HashSet<string> Models = new( Known.SelectMany( x => new[] { x.Model, x.WinterModel } ).Where( x => x is not null ), StringComparer.OrdinalIgnoreCase );

	/// <summary>Whether a model is a vehicle that drives.</summary>
	public static bool IsModel( string model ) => Models.Contains( model );

	/// <summary>Those that the installation has.</summary>
	public static VehicleKind[] ReadAll( GameMount host ) => Known.Where( x => host.HasFile( $"{Folder}{x.Id}" ) && host.FindModel( x.Model ) is not null )
		.Select( x => x.Read( host ) ).ToArray();

	VehicleKind Read( GameMount host )
	{
		var file = new VehicleFile( Id, host.ReadFile( $"{Folder}{Id}" ) );
		WeaponFile gun( string name ) => name is not null && host.ReadFile( $"weapons/mp/{name}", true ) is { } data ? new( name.ToLowerInvariant(), data ) : null;
		return new() { Id = Id, Title = Title, Team = Team, Model = Model, WinterModel = host.FindModel( WinterModel ) is null ? null : WinterModel, Wreck = Wreck, File = file, MainGun = gun( file.MainGun ), SideGun = gun( file.SideGun ), TopGun = gun( file.TopGun ) };
	}

	/// <summary>Where each kind of person sits, and the bones for that.</summary>
	public (SeatKind Kind, string Bone)[] Seats => _seats ??= [(SeatKind.Driver, "tag_player"), .. File.HasGunner ? new[] { (SeatKind.Gunner, "tag_secondary_player") } : [], .. File.Passengers > 0 ? new[] { (SeatKind.Passenger, "tag_passenger") } : []];
	(SeatKind, string)[] _seats;

	/// <summary>How far the eyes of someone behind a gun are above their feet.</summary>
	const float GunnerEyes = 59;

	/// <summary>
	/// How much lower than its bone a seat is. Behind a gun people stand with their eyes at its sights, and on tanks that's in the
	/// hatch, while the bone is on the roof. Those at the big guns stand on the ground next to it.
	/// </summary>
	public float DropOf( SeatKind seat, VehicleRig rig ) => IsFixed ? rig.PlaceOf( "tag_player" ).z :
		seat == SeatKind.Gunner && rig.Has( "tag_secondary_view" ) && rig.Has( "tag_secondary_player" ) ? MathF.Max( 0, GunnerEyes - rig.PlaceOf( "tag_secondary_view" ).z + rig.PlaceOf( "tag_secondary_player" ).z ) : 0;

	/// <summary>Whether others can see whoever sits there.</summary>
	public bool IsOpen( SeatKind seat ) => !IsTank || seat != SeatKind.Driver;

	/// <summary>The bones of one of its models, which are the same in all of them but not always in the same place.</summary>
	public VehicleRig RigOf( GameMount host, string model )
	{
		lock ( _rigs ) return _rigs.TryGetValue( model, out var known ) ? known : _rigs[model] = host.ReadShape( model ) is { } shape ? new( shape.Bones ) : null;
	}
	readonly Dictionary<string, VehicleRig> _rigs = [];

	/// <summary>What it bumps into things with: high enough above the ground to get over small ones, and sloped at both ends.</summary>
	public List<Vector3>[] Hulls( GameMount host )
	{
		var rig = RigOf( host, Model );
		float turret = rig.PlaceOf( "tag_turret" ).z;
		// Not so high that it hides who stands in the hatch, whose bone is on the roof
		float roof = MathF.Min( turret + 40, rig.Has( "tag_secondary_player" ) ? rig.PlaceOf( "tag_secondary_player" ).z - 5 : float.MaxValue );
		if ( IsFixed ) return [Box( -46, 46, 46, 0, 70, 0 )];
		if ( !IsTank ) return [Box( -File.Back - 22, File.Front + 20, 36, 16, 46, 10 )];
		return [Box( -File.Back, File.Front, 58, File.StepHeight * 0.6f, turret, 26 ), Box( rig.PlaceOf( "tag_turret" ).x - 52, rig.PlaceOf( "tag_turret" ).x + 48, 42, turret, roof, 0 )];
	}

	/// <param name="slope">How much shorter it is at the bottom than halfway up.</param>
	static List<Vector3> Box( float back, float front, float side, float low, float high, float slope )
	{
		float middle = low + slope;
		var points = new List<Vector3>();
		foreach ( float y in new[] { -side, side } )
		{
			points.Add( new( back + slope, y, low ) );
			points.Add( new( front - slope, y, low ) );
			points.Add( new( back, y, high ) );
			points.Add( new( front - slope * 0.4f, y, high ) );
			if ( slope <= 0 ) continue;
			points.Add( new( back, y, middle ) );
			points.Add( new( front, y, middle ) );
		}
		return points;
	}
}

/// <summary>Where the bones of a vehicle are at rest, and how they hang together.</summary>
sealed class VehicleRig
{
	readonly GameBone[] _bones;
	readonly Transform[] _rest;
	readonly Dictionary<string, int> _numbers = new( StringComparer.OrdinalIgnoreCase );

	public VehicleRig( GameBone[] bones )
	{
		_bones = bones;
		_rest = BoneSpot.Of( bones ).Select( x => x.ToTransform() ).ToArray();
		for ( int i = 0; i < bones.Length; i++ ) _numbers.TryAdd( bones[i].Name, i );
		MainAim = AimOf( "tag_barrel", "tag_flash" );
		TopAim = AimOf( "tag_secondary_gun", "tag_secondary_flash" );
	}

	/// <summary>Where the guns point at rest. The Flak's isn't quite straight.</summary>
	public Angles MainAim { get; }
	public Angles TopAim { get; }

	Angles AimOf( string gun, string muzzle )
	{
		if ( !Has( gun ) || !Has( muzzle ) ) return default;
		// The longer the barrel, the better its own direction is known. On those mounted off to a side, only its bone knows
		var way = _rest[_numbers[muzzle]].Rotation.Forward;
		return Rotation.LookAt( way ).Angles().WithRoll( 0 );
	}

	public int Count => _bones.Length;
	public string NameOf( int bone ) => _bones[bone].Name;
	public bool Has( string bone ) => _numbers.ContainsKey( bone );
	public int NumberOf( string bone ) => _numbers.GetValueOrDefault( bone, -1 );
	public Transform RestOf( string bone ) => Has( bone ) ? _rest[_numbers[bone]] : global::Transform.Zero;
	public Vector3 PlaceOf( string bone ) => RestOf( bone ).Position;

	/// <summary>
	/// Put every bone where it goes when some of them turn or move. Turns are around the vehicle's own directions, as the bones'
	/// are all over the place.
	/// </summary>
	/// <param name="moves">What some bones do on top of what they hang from.</param>
	/// <param name="into">Where they all are then, from the vehicle's own place.</param>
	public void Pose( Dictionary<int, (Vector3 Shift, Rotation Turn)> moves, Transform[] into )
	{
		// What happened to everything that hangs from a bone, as a turn around the vehicle's middle and a shift after that
		Span<Vector3> shifts = stackalloc Vector3[_bones.Length];
		Span<Rotation> turns = stackalloc Rotation[_bones.Length];
		for ( int i = 0; i < _bones.Length; i++ )
		{
			int parent = _bones[i].Parent;
			var (shift, turn) = parent < 0 ? (Vector3.Zero, Rotation.Identity) : (shifts[parent], turns[parent]);
			if ( moves.TryGetValue( i, out var own ) )
			{
				var at = _rest[i].Position;
				shift += turn * (at + own.Shift - own.Turn * at);
				turn *= own.Turn;
			}
			(shifts[i], turns[i]) = (shift, turn);
			into[i] = new Transform( shift + turn * _rest[i].Position, turn * _rest[i].Rotation );
		}
	}
}

/// <summary>The solid part of a vehicle.</summary>
sealed class VehicleShape( VehicleKind kind ) : ResourceLoader<GameMount>
{
	public static string PathOf( string id ) => $"vehicles/{id}_shape";
	public static string FullPathOf( string id ) => $"mount://{GameMount.Id}/{PathOf( id )}.vmdl";

	protected override object Load()
	{
		var builder = Model.Builder.WithName( Path ).WithMass( kind.IsTank ? 40000 : kind.IsFixed ? 8000 : 6000 );
		foreach ( var hull in kind.Hulls( Host ) ) builder.AddCollisionHull( hull );
		return builder.Create();
	}
}
