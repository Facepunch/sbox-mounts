using Marathon.Formats;

namespace Marathon;

/// <summary>One jet: where on the skeleton it sits, and what comes out of it.</summary>
internal sealed record JetNozzle( uint Name, int Bone, Vector3 Position, Rotation Rotation, TigerEmitter Emitter );

/// <summary>
/// The robots' jets, read from the parts that hang them on the body. Each part names its mounting points
/// and the effects on them; the emitters say the rest. See docs/effects.md.
/// </summary>
internal static class JetCatalog
{
	const uint SystemClass = 0x808081E8, EmitterClass = 0x808081EF, PointsClass = 0x8080A87C;

	/// <summary>Curves in the robots' clips, by name hash: anim_jet_thrust, _thrust_boost and _boot_thrust.</summary>
	public const uint Thrust = 0x551746F7, Boost = 0x96F8310F, BootThrust = 0x893B043A;

	/// <summary>
	/// Hanging in the air on the jets, and coming down from it. The clips' names aren't known: these two hold
	/// the body and boot jets at a half and fade them out. The plain falling clip holds them at nothing.
	/// </summary>
	public const uint Hover = 0x80A62F54, HoverLand = 0x80A62ED3;

	/// <summary>What the emitters read: jet_thrust_center, _left, _right, _boot_left, _boot_right and is_alive.</summary>
	public const uint Center = 0x7CFD376D, Left = 0x5F581A65, Right = 0x9192F490, BootLeft = 0x84172106, BootRight = 0xC32985C5, Alive = 0x7A3B2DB7;

	const uint Boots = 0x80A62D6D, OneOnBack = 0x80A62D56, ThreeOnBack = 0x80A96341, AssaultBack = 0x80A966FD;

	static (uint Markers, uint[] Parts) Of( EnemyRole role ) => role switch
	{
		EnemyRole.Grenadier => (0x80A96344, [ThreeOnBack, Boots]),
		EnemyRole.Assault => (0x80A96700, [AssaultBack, Boots]),
		EnemyRole.Ghost or EnemyRole.Warden => (0x80A62D75, [OneOnBack, Boots]),
		EnemyRole.Recruit => (0x80A636E1, [OneOnBack]),
		EnemyRole.Scout => (0x80A96CAB, [ThreeOnBack]),
		_ => (0, []),
	};

	public static bool Has( EnemyKind kind ) => Of( kind.Role ).Parts.Length > 0;

	/// <summary>Reads a robot's jets. Every robot needs its own emitters, as they remember their thrust.</summary>
	public static JetNozzle[] Read( MarathonMount mount, EnemyKind kind )
	{
		var (markersTag, parts) = Of( kind.Role );
		if ( parts.Length == 0 ) return [];
		var markers = GunMarkers.Read( mount.ReadTag( markersTag ) );
		var found = new List<JetNozzle>();
		foreach ( var part in parts )
		{
			var d = mount.ReadTag( part );
			var points = Points( d );
			for ( int o = 0; d is not null && o + 36 <= d.Length; o += 4 )
			{
				if ( mount.TagClass( BitConverter.ToUInt32( d, o ) ) != SystemClass ) continue;
				uint point = BitConverter.ToUInt32( d, o + 32 );
				if ( point >= points.Length || !markers.TryGetValue( points[point], out var marker ) ) continue;
				var system = mount.ReadTag( BitConverter.ToUInt32( d, o ) );
				for ( int s = 0; system is not null && s + 4 <= system.Length; s += 4 )
				{
					if ( mount.TagClass( BitConverter.ToUInt32( system, s ) ) != EmitterClass ) continue;
					if ( TigerEmitter.Read( mount.ReadTag( BitConverter.ToUInt32( system, s ) ) ) is { } emitter )
						found.Add( new JetNozzle( points[point], marker.Bone, marker.Position, marker.Rotation, emitter ) );
					break;
				}
			}
		}
		return [.. found];
	}

	static uint[] Points( byte[] d )
	{
		var points = new List<uint>();
		for ( int o = 0; d is not null && o + 20 <= d.Length; o += 4 )
		{
			if ( BitConverter.ToUInt32( d, o ) != 0x8080BFCD || BitConverter.ToUInt32( d, o + 12 ) != PointsClass ) continue;
			long count = BitConverter.ToInt64( d, o + 4 );
			if ( count is < 1 or > 16 ) continue;
			for ( int i = 0; i < count && o + 24 + i * 4 <= d.Length; i++ ) points.Add( BitConverter.ToUInt32( d, o + 20 + i * 4 ) );
			break;
		}
		return [.. points];
	}
}
