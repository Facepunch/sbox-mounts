namespace IWEngine.WorldAtWar;

// Doors, windows, shops and everything else in a map that changes while people play
public sealed partial class MapFiller
{
	readonly Dictionary<(string, int, bool), Model> _looks = [];

	async Task BuildThings( GameObject root, Plan plan, Func<Task<bool>> rest )
	{
		var layout = plan.Layout;
		foreach ( var part in layout.Still )
		{
			Make( root, plan, part );
			if ( !await rest() ) return;
		}
		foreach ( var barrier in layout.Barriers )
		{
			var thing = Child( root, "Barrier", global::Transform.Zero ).AddComponent<Barrier>( false );
			thing.Plan = barrier;
			thing.Parts = barrier.Parts.Select( x => Make( thing.GameObject, plan, x ) ).ToArray();
			thing.Enabled = true;
			if ( !await rest() ) return;
		}
		foreach ( var window in layout.Windows )
		{
			var thing = Child( root, "Window", window.Frame ).AddComponent<BarredWindow>( false );
			thing.Plan = window;
			// Bullets and people who look for a way go past boards
			thing.Parts = window.Boards.Select( x => Make( thing.GameObject, plan, x, false ) ).ToArray();
			foreach ( var wall in window.Walls ) Make( thing.GameObject, plan, wall );
			thing.Enabled = true;
			if ( !await rest() ) return;
		}
		foreach ( var wall in layout.Walls )
		{
			var thing = Child( root, "Wall gun", new Transform( wall.Counter ) ).AddComponent<WallShop>( false );
			thing.Plan = wall;
			thing.Part = wall.Show is null ? null : Make( thing.GameObject, plan, wall.Show, false );
			thing.Enabled = true;
		}
		foreach ( var machine in layout.Machines )
		{
			var thing = Child( root, Perks.TitleOf( machine.Perk ), machine.Shape.At ).AddComponent<PerkMachine>( false );
			thing.Plan = machine;
			thing.Body = Make( thing.GameObject, plan, machine.Shape );
			thing.Lit = Look( plan, machine.Shape with { Model = $"{machine.Shape.Model}_on" }, true );
			if ( machine.Perk == Perk.None )
			{
				thing.Pack = Child( root, "Pack-a-Punch", machine.Shape.At ).AddComponent<PackMachine>( false );
				thing.Pack.Flag = machine.Sign is null ? null : Make( thing.Pack.GameObject, plan, machine.Sign, false );
				thing.Pack.Enabled = true;
			}
			thing.Enabled = true;
			if ( !await rest() ) return;
		}
		if ( layout.Boxes.Length > 0 )
		{
			var box = Child( root, "Mystery Box", global::Transform.Zero ).AddComponent<MysteryBox>( false );
			box.Plans = layout.Boxes;
			box.Parts = layout.Boxes.Select( x => (Make( box.GameObject, plan, x.Base ), Make( box.GameObject, plan, x.Lid, false ), x.Rubble is null ? null : Make( box.GameObject, plan, x.Rubble )) ).ToArray();
			box.Enabled = true;
		}
		if ( layout.Power is { } power )
		{
			var lever = Child( root, "Power switch", new Transform( power.Counter ) ).AddComponent<PowerSwitch>( false );
			lever.Plan = power;
			lever.Handle = power.Handle is null ? null : Make( lever.GameObject, plan, power.Handle, false );
			lever.Enabled = true;
		}
		foreach ( var trap in layout.Traps )
		{
			var thing = Child( root, "Trap", global::Transform.Zero ).AddComponent<Trap>( false );
			thing.Plan = trap;
			thing.Levers = trap.Levers.Select( x => x.Handle is null ? null : Make( thing.GameObject, plan, x.Handle, false ) ).ToArray();
			thing.Lamps = trap.Lamps.Select( x => Make( thing.GameObject, plan, x.Shape, false ) ).ToArray();
			thing.LampLooks = LampLooks( plan );
			if ( trap.Machine is { } box )
			{
				thing.Machine = Make( thing.GameObject, plan, box );
				(thing.MachineOff, thing.MachineOn) = (Look( plan, box, true ), Look( plan, box with { Model = $"{box.Model}_on" }, true ));
			}
			if ( trap.Flogger is { } flogger )
			{
				thing.Log = Make( thing.GameObject, plan, flogger.Log );
				thing.Pulley = flogger.Pulley is null ? null : Make( thing.GameObject, plan, flogger.Pulley );
			}
			thing.Blocks = Corners( plan, trap.Area );
			thing.Enabled = true;
			for ( int i = 0; i < trap.Levers.Length; i++ )
			{
				var lever = Child( root, "Trap lever", new Transform( trap.Levers[i].Counter ) ).AddComponent<TrapLever>();
				(lever.Trap, lever.Number) = (thing, i);
			}
			if ( !await rest() ) return;
		}
		if ( layout.Zip is { } zip )
		{
			var line = Child( root, "Zip line", global::Transform.Zero ).AddComponent<ZipLine>( false );
			GameObject make( PartPlan part, bool solid = true ) => part is null ? null : Make( line.GameObject, plan, part, solid );
			line.Plan = zip;
			(line.Cage, line.Handle, line.HandleBox, line.Gate, line.Edge, line.Lever) = (make( zip.Cage ), make( zip.Handle, false ), make( zip.HandleBox, false ), make( zip.Gate ), make( zip.Edge ), make( zip.Lever.Handle, false ));
			(line.Walls, line.Pulleys) = (zip.Walls.Select( x => make( x ) ).ToArray(), zip.Pulleys.Select( x => make( x, false ) ).ToArray());
			(line.Inside, line.Reach, line.Start) = (Corners( plan, zip.Inside ), Corners( plan, zip.Reach ), Corners( plan, zip.Start ));
			line.Enabled = true;
			foreach ( var (kind, at) in new[] { (ZipCounter.Lever, zip.Lever.Counter), (ZipCounter.Cage, zip.CageCounter), (ZipCounter.Gate, zip.GateCounter) } )
			{
				var counter = Child( root, "Zip line counter", new Transform( at ) ).AddComponent<ZipCounter>();
				(counter.Line, counter.Kind) = (line, kind);
			}
		}
		await BuildLife( root, plan, rest );
		if ( layout.Teleport is { } teleport )
		{
			var machine = Child( root, "Teleporters", global::Transform.Zero ).AddComponent<Teleporters>( false );
			machine.Plan = teleport;
			machine.Door = Make( machine.GameObject, plan, teleport.Door );
			machine.DoorWalls = teleport.DoorWalls.Select( x => Make( machine.GameObject, plan, x ) ).ToArray();
			machine.Lamps = teleport.Lamps.Select( x => Make( machine.GameObject, plan, x.Shape, false ) ).ToArray();
			machine.LampLooks = LampLooks( plan );
			machine.Enabled = true;
			for ( int i = -1; i < teleport.Pads.Length; i++ ) Child( root, "Teleporter", new Transform( i < 0 ? teleport.CoreCounter : teleport.Pads[i].Counter ) ).AddComponent<TeleportPad>().Pad = i;
		}
	}

	async Task BuildLife( GameObject root, Plan plan, Func<Task<bool>> rest )
	{
		var life = plan.Layout.Life;
		for ( int i = 0; i < life.Barrels.Length; i++ )
		{
			var barrel = Child( root, "Barrel", life.Barrels[i].Shape.At ).AddComponent<Barrel>( false );
			(barrel.Plan, barrel.Number) = (life.Barrels[i], i);
			barrel.Body = Make( barrel.GameObject, plan, life.Barrels[i].Shape );
			barrel.Block = life.Barrels[i].Block is { } block ? Make( root, plan, block ) : null;
			barrel.Whole = Look( plan, life.Barrels[i].Shape, true );
			barrel.Broken = Look( plan, life.Barrels[i].Shape with { Model = ScenePlan.BrokenBarrel }, true );
			barrel.Enabled = true;
			if ( !await rest() ) return;
		}
		foreach ( var secret in life.Secrets )
		{
			var thing = Child( root, "Secret", new Transform( secret.At ) ).AddComponent<Secret>( false );
			thing.Plan = secret;
			thing.Body = secret.Shape is null ? null : Make( thing.GameObject, plan, secret.Shape, secret.Kind != SecretKind.Treat );
			thing.Blocks = secret.Area is null ? [] : Corners( plan, secret.Area );
			thing.Enabled = true;
			if ( !await rest() ) return;
		}
		for ( int i = 0; i < life.Floaters.Length; i++ )
		{
			var thing = Child( root, "Floater", global::Transform.Zero ).AddComponent<Floater>( false );
			(thing.Plan, thing.Number, thing.Spots, thing.End) = (life.Floaters[i], i, life.FloatSpots, life.FlySpot);
			thing.Body = Make( thing.GameObject, plan, life.Floaters[i], false );
			thing.Enabled = true;
		}
		var scenery = Child( root, "Scenery", global::Transform.Zero ).AddComponent<MapLife>( false );
		scenery.Plan = life;
		scenery.Bumps = life.Bumps.Select( x => Corners( plan, x.Area ) ).ToArray();
		scenery.Enabled = true;
	}

	/// <summary>The corners of the blocks of something, from where it is.</summary>
	static Vector3[][] Corners( Plan plan, PartPlan part ) => part.Shape < 0 || part.Shape >= plan.Hulls.Length ? [] : plan.Hulls[part.Shape].Where( x => x.Corners.Length > 0 )
		.Select( x => Enumerable.Range( 0, x.Corners.Length / 3 ).Select( y => new Vector3( x.Corners[y * 3], x.Corners[y * 3 + 1], x.Corners[y * 3 + 2] ) ).ToArray() ).ToArray();

	/// <summary>How a lamp looks when it's off, red and green.</summary>
	Model[] LampLooks( Plan plan ) => new[] { TeleportPlan.LampOff, TeleportPlan.LampRed, TeleportPlan.LampGreen }.Select( x => Look( plan, new( global::Transform.Zero, -1, x ), false ) ).ToArray();

	/// <summary>Put up something that can move or go away.</summary>
	GameObject Make( GameObject parent, Plan plan, PartPlan part, bool solid = true )
	{
		var thing = Child( parent, part.Model ?? $"Shape {part.Shape}", part.At );
		if ( part.IsWall )
		{
			if ( part.Shape < plan.Hulls.Length ) AddClips( thing, $"wall_{part.Shape}", plan.Hulls[part.Shape], part.At );
			return thing;
		}
		// The game has simpler blocks for these to bump into
		bool blocks = solid && part.Shape >= 0 && part.Shape < plan.Hulls.Length && plan.Hulls[part.Shape].Length > 0;
		if ( Look( plan, part, solid && !blocks ) is { } model ) Show( thing, model, solid && !blocks );
		if ( blocks ) AddClips( thing, $"shape_{part.Shape}", plan.Hulls[part.Shape], part.At, true );
		return thing;
	}

	Model Look( Plan plan, PartPlan part, bool solid )
	{
		var key = (part.Model, part.Shape, solid);
		if ( _looks.TryGetValue( key, out var model ) ) return model;
		var pieces = part.Model is null ? plan.Movers.GetValueOrDefault( part.Shape ) : plan.Shapes.GetValueOrDefault( part.Model )?.Select( x => (x, -1) ).ToArray();
		return _looks[key] = pieces is { Length: > 0 } ? Create( $"part_{part.Model ?? part.Shape.ToString()}{(solid ? "_solid" : "")}", pieces, solid ) : null;
	}
}
