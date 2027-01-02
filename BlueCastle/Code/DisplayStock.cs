using Sandbox;
using System;
using System.Linq;

namespace BlueCastle;

// Finite, host-operated supplies for Sandbox. A shelf dispenses physical
// props from the mount's registered models. There is no inventory dependency.
[Hide]
public sealed class DisplayStock : Component, Component.IPressable
{
	[Property] public string[] Items { get; set; } = [];
	[Property] public string[] Labels { get; set; } = [];
	internal int Taken { get; set; }
	internal Action<int> Consumed { get; set; }
	TimeUntil blocked;
	bool Available => Networking.IsHost && Taken < Items.Length && Taken < Labels.Length;

	static (string Key, string Label)[] Contents( string name ) => name switch
	{
		"steelshelving" or "steel_shelving" => [("boxofnails", "Box of nails")],
		"smackable_warehouse_shelf" => [("boxofnails", "Box of nails"), ("powerdrill", "Power drill"), ("wrench_large", "Large wrench")],
		"paintingdispenser" => [("stickin_painting", "Painting"), ("stickin_painting", "Painting")],
		"n03_ps_int_shelf01" or "n03_ps_int_shelf02" => [("boxofnails", "Box of nails"), ("crowbar", "Crowbar")],
		"n03_ps_int_shelf03" or "n03_ps_int_shelf005" or "n03_ps_int_shelf04" or "n03_ps_int_shelf05" => [("broadsword", "Broadsword")],
		"n09_int_shelf01" or "n15_int_shelfa_01" or "n15_int_shelfa_02" => [("orangejuice", "Orange juice"), ("snack", "Snack"), ("milk", "Milk")],
		"s05_smallshelves" or "s09_int_shelf" or "z07_202_glass_shelves" => [("handbag", "Handbag")],
		"z03_ar_sec_shelves" or "z07_securityshelf_01" => [("baseballbat", "Baseball bat")],
		"z03_shelves01" or "z03_shelves02" or "z03_shelves03" or "z03_shelves05" => [("orangejuice", "Orange juice"), ("snack", "Snack"), ("milk", "Milk")],
		"z03_v_shelf01" => [("pan", "Pan")],
		"z04_st_shelves" or "z04_store_shelves2" => [("romancandle", "Roman candle")],
		"z05_shelf01" => [("hotdog", "Hot dog")],
		"z06_lom_shelves" => [("coffee", "Coffee")],
		"z08_203_shelf" => [("hanger", "Hanger")],
		"z14_middleshelves" or "z14_sideshelves" => [("snack", "Snack"), ("juice", "Juice")],
		_ when name.EndsWith( "_dispenser" ) => [Dispenser( name[..^10] )],
		_ => []
	};

	// Several packages shorten or reorder the dispenser's item name.
	static (string, string) Dispenser( string name )
	{
		var key = name switch
		{
			"box_of_nails" or "chef_knife" or "motor_oil" or "saw_blade" or "meat_cleaver" => name.Replace( "_", "" ),
			"grenade_crate" or "dynamite_crate" => name[..^6],
			"large_wrench" => "wrench_large",
			"orange_juice_zipgas" => "orange_juice",
			"green_pepper" => "green_peppers",
			"assault_rifle_crate" => "assult_rifle",
			_ => name
		};
		string label = name.Replace( "_crate", "" ).Replace( "_zipgas", "" ).Replace( '_', ' ' );
		return (key, label.ToTitleCase());
	}

	internal static bool HasStock( string name ) => Contents( name ).Length != 0;

	internal static string Shelf( Draw draw )
	{
		string shape = draw.Shape;
		if ( !shape.StartsWith( "mesh", StringComparison.OrdinalIgnoreCase ) ||
			!shape.Contains( "shel", StringComparison.OrdinalIgnoreCase ) ) return null;
		string key = shape[4..].ToLowerInvariant();
		return HasStock( key ) ? key : null;
	}

	internal static DisplayStock Attach( GameObject fixture, GameMount mount )
	{
		var list = Contents( fixture.Name );
		if ( list.Length == 0 ) return null;
		var supported = list.Where( v => mount.ItemNames.Contains( v.Key ) ).ToArray();
		if ( supported.Length == 0 ) return null;
		var stock = fixture.AddComponent<DisplayStock>();
		stock.Items = supported.Select( v => $"mount://{mount.Ident}/models/items/{v.Key}.vmdl" ).ToArray();
		stock.Labels = supported.Select( v => v.Label ).ToArray();
		return stock;
	}

	IPressable.Tooltip? IPressable.GetTooltip( IPressable.Event e )
	{
		if ( !Available ) return null;
		string hint = blocked > 0 ? "Make room for the prop" : $"Dispense {Labels[Taken]} ({Items.Length - Taken} left)";
		return new IPressable.Tooltip( hint, "inventory_2", null );
	}

	bool IPressable.CanPress( IPressable.Event e ) => Available && e.Source.IsValid();

	bool IPressable.Press( IPressable.Event e )
	{
		if ( !Available || !e.Source.IsValid() ) return false;
		var ray = e.Ray;
		if ( ray is null && e.Source is PlayerController player )
			ray = new Ray( player.EyePosition, player.EyeAngles.Forward );
		if ( ray is not { } aim || aim.Position.Distance( e.Source.WorldPosition ) > 104 ) return false;

		var hit = Scene.Trace.Ray( aim, 132 ).IgnoreGameObjectHierarchy( e.Source.GameObject ).WithoutTags( "trigger" ).Run();
		if ( !hit.Hit || hit.GameObject != GameObject ) return false;
		var model = Model.Load( Items[Taken] );
		if ( !model.IsValid() || model.IsError || model.PhysicsBounds.Size.Length < 0.01f ) return false;
		if ( !TryPlace( model.Bounds, aim.Position, hit.EndPosition, out var pose ) )
		{
			blocked = 1;
			return false;
		}

		var prop = new GameObject( false, Labels[Taken] );
		prop.WorldTransform = pose;
		prop.Tags.Add( "removable" );
		prop.AddComponent<Prop>().Model = model;
		prop.NetworkSpawn( true, null );
		blocked = 0;
		Taken++;
		Consumed?.Invoke( Taken );
		return true;
	}

	bool TryPlace( BBox bounds, Vector3 eye, Vector3 hit, out Transform pose )
	{
		pose = default;
		var gap = (hit - eye).WithZ( 0 );
		float depth = MathF.Min( bounds.Size.x, bounds.Size.y ) * 0.5f;
		if ( gap.Length < 26 + depth * 2 ) return false;

		// Present long items across the line of sight. Sweep the whole
		// volume between the player and the shelf before creating a prop.
		var direction = gap.Normal;
		var turn = Rotation.LookAt( direction );
		// Rest flat blades and tools on their edge first. Even a short
		// fall face down can cross a floor triangle in a physics tick.
		if ( bounds.Size.z < 2 && depth > 2 ) turn *= Rotation.FromPitch( 90 );
		if ( bounds.Size.x > bounds.Size.y ) turn *= Rotation.FromYaw( 90 );
		var box = BBox.FromPoints( bounds.Corners.Select( p => turn * (p - bounds.Center) ).ToArray() );
		var hull = new BBox( box.Mins - Vector3.One, box.Maxs + Vector3.One );
		var level = eye - Vector3.Up * 14;
		var start = level + direction * (22 + depth);
		var end = level + direction * (gap.Length - depth - 3);
		var space = Scene.Trace.Box( hull, start, end ).WithoutTags( "trigger" ).Run();
		if ( space.StartedSolid || (space.Hit && space.Distance < 1) ) return false;

		// Set the prop just above the nearest stable counter or floor.
		var drop = space.EndPosition;
		bool placed = false;
		var side = Vector3.Cross( Vector3.Up, direction ) * (MathF.Max( bounds.Size.x, bounds.Size.y ) * 0.3f);
		for ( int step = 0; step <= 4; ++step )
		{
			var from = Vector3.Lerp( space.EndPosition, start, step * 0.25f );
			var support = Scene.Trace.Box( box, from, from - Vector3.Up * 80 ).WithoutTags( "trigger" ).Run();
			if ( support.StartedSolid ) continue;
			if ( !support.Hit )
			{
				drop = from;
				placed = true;
				break;
			}

			// Avoid balancing a long item on a narrow rail. Check the
			// middle and both sides before settling it on the surface.
			var foot = support.EndPosition + Vector3.Up * box.Mins.z;
			bool Supported( Vector3 offset )
			{
				var down = Scene.Trace.Ray( from + offset, foot + offset - Vector3.Up * 3 ).WithoutTags( "trigger" ).Run();
				return down.Hit && !down.StartedSolid && down.Normal.z > 0.6f;
			}

			if ( !Supported( Vector3.Zero ) || !Supported( side ) || !Supported( -side ) ) continue;
			drop = support.EndPosition + Vector3.Up * MathF.Min( 0.5f, support.Distance );
			placed = true;
			break;
		}
		if ( !placed ) return false;
		pose = new Transform( drop - turn * bounds.Center, turn );
		return true;
	}
}
