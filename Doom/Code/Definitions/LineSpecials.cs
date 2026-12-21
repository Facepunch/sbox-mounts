namespace Doom;

/// <summary>How a linedef special is set off.</summary>
public enum LineTrigger
{
	/// <summary>Not triggered by anything (scrollers and other continuous effects).</summary>
	None,

	/// <summary>W: the player crosses the line.</summary>
	Walk,

	/// <summary>S: the player uses (presses) the front of the line, usually a switch.</summary>
	Use,

	/// <summary>G: the player shoots the line.</summary>
	Shoot,

	/// <summary>Push the front of the line to operate its back sector.</summary>
	Push,
}

[System.Flags]
public enum Keys
{
	None = 0,
	RedCard = 1, BlueCard = 2, YellowCard = 4,
	RedSkull = 8, BlueSkull = 16, YellowSkull = 32,
	Red = RedCard | RedSkull, Blue = BlueCard | BlueSkull, Yellow = YellowCard | YellowSkull,
	All = Red | Blue | Yellow
}

/// <summary>
/// Actions available to lines. Moving sectors resolve their destination from neighbouring heights.
/// </summary>
public enum SectorAction
{
	None,

	// Doors. Doors move the ceiling.
	DoorRaise,
	DoorOpen,
	DoorClose,
	DoorCloseWaitOpen,
	DoorBlazeRaise,
	DoorBlazeOpen,
	DoorBlazeClose,

	// Floors.
	FloorLowerToHighest,
	FloorLowerToLowest,
	FloorTurboLower,
	FloorLowerAndChange,
	FloorRaiseToLowestCeiling,
	FloorRaiseCrush,
	FloorRaiseToNearest,
	FloorLowerToNearest,
	ElevatorUp,
	ElevatorDown,
	ElevatorToFloor,
	FloorRaiseTurbo,
	FloorRaise24,
	FloorRaise24AndChange,
	FloorRaise512,
	FloorRaiseToTexture,

	// Ceilings.
	CeilingLowerToFloor,
	CeilingLowerAndCrush,
	CeilingRaiseToHighest,
	CeilingCrushAndRaise,
	CeilingFastCrushAndRaise,
	CeilingSilentCrushAndRaise,
	CeilingCrushStop,

	// Lifts. Amount is the raise height for PlatRaiseAndChange.
	PlatDownWaitUpStay,
	PlatBlazeDownWaitUpStay,
	PlatPerpetualRaise,
	PlatRaiseAndChange,
	PlatRaiseToNearestAndChange,
	PlatStop,
	GeneralizedPlane,
	GeneralizedCrusher,
	GeneralizedLift,
	GeneralizedDoor,

	// Everything else.
	Stairs8,
	Stairs16Turbo,
	Donut,
	Teleport,
	SilentTeleport,
	LineTeleport,
	Exit,
	SecretExit,

	/// <summary>Light to Amount, or to the brightest neighbour when Amount is 0.</summary>
	LightTurnOn,

	/// <summary>Light to the darkest neighbour.</summary>
	LightTurnOff,

	LightStartStrobing,

	/// <summary>Scroll the front wall by the given amount per tic, or by the sidedef offsets when zero.</summary>
	ScrollWall,
	GeneralizedStairs,
}

/// <summary>A linedef special, including its trigger and target action.</summary>
/// <param name="SecondaryIfIdle">Only try the secondary action if the first did not start.</param>
/// <param name="Id">The special number stored on the linedef.</param>
/// <param name="Trigger">How it is set off.</param>
/// <param name="Repeat">If false the special is cleared after it fires (once for walk lines, once it succeeds for switches).</param>
/// <param name="Action">What it does.</param>
/// <param name="Secondary">A second action run on the same tag, after the first.</param>
/// <param name="Amount">Extra parameter: plat raise height or light level.</param>
/// <param name="Monsters">Monsters can trigger it too.</param>
/// <param name="Key">Key needed to use it.</param>
public sealed record LineSpecial( int Id, LineTrigger Trigger, bool Repeat, SectorAction Action,
	SectorAction Secondary = SectorAction.None, int Amount = 0, bool Monsters = false, Keys Key = Keys.None, bool SecondaryIfIdle = false )
{
	/// <summary>True if the special acts on tagged sectors, so it is meaningless without a tag.</summary>
	public bool UsesTag => Trigger is not LineTrigger.Push and not LineTrigger.None
		&& Action is not (SectorAction.Exit or SectorAction.SecretExit);
}

public static class LineSpecials
{
	/// <summary>Supported map actions indexed by linedef type.</summary>
	public static readonly IReadOnlyDictionary<int, LineSpecial> ById = Build();

	private static IReadOnlyDictionary<int, LineSpecial> Build()
	{
		LineSpecial[] specials =
		[
			D( 1, true, SectorAction.DoorRaise, monsters: true ),
			D( 26, true, SectorAction.DoorRaise, key: Keys.Blue ),
			D( 27, true, SectorAction.DoorRaise, key: Keys.Yellow ),
			D( 28, true, SectorAction.DoorRaise, key: Keys.Red ),
			D( 31, false, SectorAction.DoorOpen ),
			D( 32, false, SectorAction.DoorOpen, key: Keys.Blue ),
			D( 33, false, SectorAction.DoorOpen, key: Keys.Red ),
			D( 34, false, SectorAction.DoorOpen, key: Keys.Yellow ),
			D( 117, true, SectorAction.DoorBlazeRaise ),
			D( 118, false, SectorAction.DoorBlazeOpen ),
			new( 166, LineTrigger.Use, false, SectorAction.CeilingRaiseToHighest, SectorAction.FloorLowerToLowest, SecondaryIfIdle: true ),
			new( 186, LineTrigger.Use, true, SectorAction.CeilingRaiseToHighest, SectorAction.FloorLowerToLowest, SecondaryIfIdle: true ),
			G( 24, false, SectorAction.FloorRaiseToLowestCeiling ),
			G( 46, true, SectorAction.DoorOpen, monsters: true ),
			G( 47, false, SectorAction.PlatRaiseToNearestAndChange ),
			G( 197, false, SectorAction.Exit ),
			G( 198, false, SectorAction.SecretExit ),
			new( 48, LineTrigger.None, true, SectorAction.ScrollWall, Amount: 1 ),
			new( 85, LineTrigger.None, true, SectorAction.ScrollWall, Amount: -1 ),
			new( 255, LineTrigger.None, true, SectorAction.ScrollWall ),
			new( 2082, LineTrigger.None, true, SectorAction.ScrollWall, Amount: 1 ),
			new( 2083, LineTrigger.None, true, SectorAction.ScrollWall, Amount: -1 ),
		];
		var byId = specials.ToDictionary( special => special.Id );

		Register( SectorAction.CeilingCrushAndRaise, walkOnce: 25, walkRepeat: 73, useOnce: 49, useRepeat: 184 );
		Register( SectorAction.CeilingCrushStop, walkOnce: 57, walkRepeat: 74, useOnce: 168, useRepeat: 188 );
		Register( SectorAction.CeilingFastCrushAndRaise, walkOnce: 6, walkRepeat: 77, useOnce: 164, useRepeat: 183 );
		Register( SectorAction.CeilingLowerAndCrush, walkOnce: 44, walkRepeat: 72, useOnce: 167, useRepeat: 187 );
		Register( SectorAction.CeilingLowerToFloor, useOnce: 41, useRepeat: 43 );
		Register( SectorAction.CeilingRaiseToHighest, walkOnce: 40, secondary: SectorAction.FloorLowerToLowest );
		Register( SectorAction.CeilingSilentCrushAndRaise, walkOnce: 141, useOnce: 165, useRepeat: 185 );
		Register( SectorAction.Donut, useOnce: 9 );
		Register( SectorAction.DoorBlazeClose, walkOnce: 110, walkRepeat: 107, useOnce: 113, useRepeat: 116 );
		Register( SectorAction.DoorBlazeOpen, walkOnce: 109, walkRepeat: 106, useOnce: 112, useRepeat: 115 );
		Register( SectorAction.DoorBlazeOpen, useOnce: 133, useRepeat: 99, key: Keys.Blue );
		Register( SectorAction.DoorBlazeOpen, useOnce: 135, useRepeat: 134, key: Keys.Red );
		Register( SectorAction.DoorBlazeOpen, useOnce: 137, useRepeat: 136, key: Keys.Yellow );
		Register( SectorAction.DoorBlazeRaise, walkOnce: 108, walkRepeat: 105, useOnce: 111, useRepeat: 114 );
		Register( SectorAction.DoorClose, walkOnce: 3, walkRepeat: 75, useOnce: 50, useRepeat: 42 );
		Register( SectorAction.DoorCloseWaitOpen, walkOnce: 16, walkRepeat: 76, useOnce: 175, useRepeat: 196 );
		Register( SectorAction.DoorOpen, walkOnce: 2, walkRepeat: 86, useOnce: 103, useRepeat: 61 );
		Register( SectorAction.DoorRaise, walkRepeat: 90, useOnce: 29, useRepeat: 63 );
		Register( SectorAction.DoorRaise, walkOnce: 4, monsters: true );
		Register( SectorAction.ElevatorDown, walkOnce: 231, walkRepeat: 232, useOnce: 233, useRepeat: 234 );
		Register( SectorAction.ElevatorToFloor, walkOnce: 235, walkRepeat: 236, useOnce: 237, useRepeat: 238 );
		Register( SectorAction.ElevatorUp, walkOnce: 227, walkRepeat: 228, useOnce: 229, useRepeat: 230 );
		Register( SectorAction.Exit, walkOnce: 52, useOnce: 11 );
		Register( SectorAction.FloorLowerAndChange, walkOnce: 37, walkRepeat: 84, useOnce: 159, useRepeat: 177 );
		Register( SectorAction.FloorLowerToHighest, walkOnce: 19, walkRepeat: 83, useOnce: 102, useRepeat: 45 );
		Register( SectorAction.FloorLowerToLowest, walkOnce: 38, walkRepeat: 82, useOnce: 23, useRepeat: 60 );
		Register( SectorAction.FloorLowerToNearest, walkOnce: 219, walkRepeat: 220, useOnce: 221, useRepeat: 222 );
		Register( SectorAction.FloorRaise24, walkOnce: 58, walkRepeat: 92, useOnce: 161, useRepeat: 180 );
		Register( SectorAction.FloorRaise24AndChange, walkOnce: 59, walkRepeat: 93, useOnce: 160, useRepeat: 179 );
		Register( SectorAction.FloorRaise512, useOnce: 140, useRepeat: 178 );
		Register( SectorAction.FloorRaiseCrush, walkOnce: 56, walkRepeat: 94, useOnce: 55, useRepeat: 65 );
		Register( SectorAction.FloorRaiseToLowestCeiling, walkOnce: 5, walkRepeat: 91, useOnce: 101, useRepeat: 64 );
		Register( SectorAction.FloorRaiseToNearest, walkOnce: 119, walkRepeat: 128, useOnce: 18, useRepeat: 69 );
		Register( SectorAction.FloorRaiseToTexture, walkOnce: 30, walkRepeat: 96, useOnce: 158, useRepeat: 176 );
		Register( SectorAction.FloorRaiseTurbo, walkOnce: 130, walkRepeat: 129, useOnce: 131, useRepeat: 132 );
		Register( SectorAction.FloorTurboLower, walkOnce: 36, walkRepeat: 98, useOnce: 71, useRepeat: 70 );
		Register( SectorAction.LightStartStrobing, walkOnce: 17, useOnce: 172, useRepeat: 193 );
		Register( SectorAction.LightTurnOff, walkOnce: 104, useOnce: 173, useRepeat: 194 );
		Register( SectorAction.LightTurnOn, walkOnce: 12, walkRepeat: 80, useOnce: 169, useRepeat: 192 );
		Register( SectorAction.LightTurnOn, walkOnce: 13, walkRepeat: 81, useOnce: 171, useRepeat: 138, amount: 255 );
		Register( SectorAction.LightTurnOn, walkOnce: 35, walkRepeat: 79, useOnce: 170, useRepeat: 139, amount: 35 );
		Register( SectorAction.LineTeleport, walkOnce: 243, walkRepeat: 244, monsters: true );
		Register( SectorAction.LineTeleport, walkOnce: 262, walkRepeat: 263, monsters: true );
		Register( SectorAction.LineTeleport, walkOnce: 264, walkRepeat: 265, monsters: true );
		Register( SectorAction.LineTeleport, walkOnce: 266, walkRepeat: 267, monsters: true );
		Register( SectorAction.PlatBlazeDownWaitUpStay, walkOnce: 121, walkRepeat: 120, useOnce: 122, useRepeat: 123 );
		Register( SectorAction.PlatDownWaitUpStay, useOnce: 21, useRepeat: 62 );
		Register( SectorAction.PlatDownWaitUpStay, walkOnce: 10, walkRepeat: 88, monsters: true );
		Register( SectorAction.PlatPerpetualRaise, walkOnce: 53, walkRepeat: 87, useOnce: 162, useRepeat: 181 );
		Register( SectorAction.PlatRaiseAndChange, useOnce: 15, useRepeat: 66, amount: 24 );
		Register( SectorAction.PlatRaiseAndChange, useOnce: 14, useRepeat: 67, amount: 32 );
		Register( SectorAction.PlatRaiseToNearestAndChange, walkOnce: 22, walkRepeat: 95, useOnce: 20, useRepeat: 68 );
		Register( SectorAction.PlatStop, walkOnce: 54, walkRepeat: 89, useOnce: 163, useRepeat: 182 );
		Register( SectorAction.SecretExit, walkOnce: 124, useOnce: 51 );
		Register( SectorAction.SilentTeleport, useOnce: 209, useRepeat: 210 );
		Register( SectorAction.SilentTeleport, walkOnce: 207, walkRepeat: 208, monsters: true );
		Register( SectorAction.SilentTeleport, walkOnce: 268, walkRepeat: 269, monsters: true );
		Register( SectorAction.Stairs16Turbo, walkOnce: 100, useOnce: 127 );
		Register( SectorAction.Stairs8, walkOnce: 8, useOnce: 7 );
		Register( SectorAction.Teleport, useOnce: 174, useRepeat: 195 );
		Register( SectorAction.Teleport, walkOnce: 39, walkRepeat: 97, monsters: true );
		Register( SectorAction.Teleport, walkOnce: 125, walkRepeat: 126, monsters: true );

		return byId;

		void Register( SectorAction action, int walkOnce = 0, int walkRepeat = 0, int useOnce = 0, int useRepeat = 0,
			int amount = 0, bool monsters = false, Keys key = Keys.None, SectorAction secondary = SectorAction.None )
		{
			Add( walkOnce, LineTrigger.Walk, false );
			Add( walkRepeat, LineTrigger.Walk, true );
			Add( useOnce, LineTrigger.Use, false );
			Add( useRepeat, LineTrigger.Use, true );

			void Add( int id, LineTrigger trigger, bool repeat )
			{
				if ( id != 0 ) byId.Add( id, new( id, trigger, repeat, action, secondary, amount, monsters, key ) );
			}
		}
	}

	internal static LineSpecial Find( int id )
	{
		var action = id switch
		{
			>= 0x2f80 and < 0x3000 => SectorAction.GeneralizedCrusher,
			>= 0x3000 and < 0x3400 => SectorAction.GeneralizedStairs,
			>= 0x3400 and < 0x3800 => SectorAction.GeneralizedLift,
			>= 0x3800 and < 0x4000 => SectorAction.GeneralizedDoor,
			>= 0x4000 and < 0x8000 when (id & 0x1000) == 0 => SectorAction.GeneralizedPlane,
			_ => SectorAction.None
		};
		if ( action == SectorAction.None ) return ById.GetValueOrDefault( id );
		var trigger = ((id >> 1) & 3) switch { 0 => LineTrigger.Walk, 1 => LineTrigger.Use, 2 => LineTrigger.Shoot, _ => LineTrigger.Push };
		if ( IsLockedDoor( id ) )
		{
			// Locked doors share the movement settings of a door with a 150-tic wait.
			return new( id, trigger, (id & 1) != 0, action, Amount: 0x3d00 | (id & 63), Key: Keys.All );
		}
		return new( id, trigger, (id & 1) != 0, action, Amount: id, Monsters: !ChangesFlat( action, id ) && (id & (action == SectorAction.GeneralizedDoor ? 128 : 32)) != 0 );
	}

	internal static bool ChangesFlat( SectorAction action, int amount ) =>
		action is SectorAction.PlatRaiseAndChange or SectorAction.PlatRaiseToNearestAndChange or SectorAction.FloorLowerAndChange or SectorAction.FloorRaise24AndChange
			|| (action == SectorAction.GeneralizedPlane && (amount & 0xc00) != 0);

	internal static bool IsGeneralized( int id ) => id is >= 0x2f80 and < 0x8000;
	internal static bool IsLockedDoor( int id ) => id is >= 0x3800 and < 0x3c00;


	private static LineSpecial D( int id, bool repeat, SectorAction action, bool monsters = false, Keys key = Keys.None )
		=> new( id, LineTrigger.Push, repeat, action, Monsters: monsters, Key: key );


	private static LineSpecial G( int id, bool repeat, SectorAction action, bool monsters = false )
		=> new( id, LineTrigger.Shoot, repeat, action, Monsters: monsters );
}
