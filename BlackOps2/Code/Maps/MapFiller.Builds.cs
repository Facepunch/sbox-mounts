using BlackOps2.Formats;

namespace BlackOps2;

// Tables, the parts for them and what comes out of it
public sealed partial class MapFiller
{
	/// <summary>Which part each bone of a finished model belongs to, or -1.</summary>
	static int[] PartsOf( ZoneBone[] bones, string[] sockets )
	{
		var parts = new int[bones.Length];
		for ( int i = 0; i < bones.Length; i++ )
		{
			parts[i] = -1;
			for ( int bone = i; bone >= 0 && parts[i] < 0; bone = bones[bone].Parent )
				parts[i] = Array.FindIndex( sockets, x => x is not null && x.Equals( bones[bone].Name, StringComparison.OrdinalIgnoreCase ) );
		}
		return parts;
	}

	/// <summary>The plane also has what's left of it on the ground.</summary>
	static ModelPiece[] WithoutScraps( ZoneBone[] bones, ModelPiece[] pieces )
	{
		var scraps = PartsOf( bones, BuildKind.PlaneScraps );
		var hidden = Enumerable.Range( 0, bones.Length ).Where( x => scraps[x] >= 0 ).ToArray();
		return hidden.Length == 0 ? pieces : pieces.Select( x => x.Without( hidden ) ).Where( x => x is not null ).ToArray();
	}

	void PutUpPrison( GameMount game, Plan plan, GameObject root )
	{
		var layout = plan.Layout;
		GameObject Solid( GameObject on, string name, Transform at )
		{
			var thing = Child( on, name, at );
			if ( !plan.Shapes.TryGetValue( name, out var pieces ) ) return thing;
			if ( !_boards.TryGetValue( $"{name}_solid", out var model ) ) _boards[$"{name}_solid"] = model = Create( game, $"{name}_prison", pieces, true );
			Show( thing, model, true );
			return thing;
		}
		foreach ( var box in layout.Shocks ) PutUp( game, plan, root, MapLayout.ShockShape, box.At ).AddComponent<ShockBox>().Plan = box;
		foreach ( var wires in layout.Sparks ) Child( root, "Loose Wires", wires ).AddComponent<LooseWires>();
		for ( int i = 0; i < layout.Chairs.Length; i++ )
		{
			var chair = Solid( root, MapLayout.ChairShape, layout.Chairs[i].At ).AddComponent<ElectricChair>();
			(chair.Index, chair.Counter) = (i, layout.Chairs[i].Counter);
		}
		if ( layout.Veils.Length == 0 ) return;
		var whole = Child( root, "Veils", global::Transform.Zero );
		whole.AddComponent<Veils>().Parts = layout.Veils.Select( ( x, i ) =>
		{
			if ( x.Blocks is null ) return Solid( whole, x.Model, x.At );
			var part = Child( whole, "Clip", x.At );
			AddClips( part, $"veil_{i}", x.Blocks );
			return part;
		} ).ToArray();
	}

	void PutUpSecrets( GameMount game, Plan plan, GameObject root )
	{
		var layout = plan.Layout;
		foreach ( var song in layout.Songs )
			for ( int i = 0; i < song.All.Length; i++ )
			{
				var spot = Child( root, "Song Spot", new Transform( song.All[i] ) ).AddComponent<SongSpot>();
				(spot.Plan, spot.Index) = (song, i);
			}
		foreach ( var (kind, name, at) in layout.Hands )
		{
			var hand = PutUp( game, plan, root, name, at ).AddComponent<KillHand>();
			(hand.Kind, hand.Rest) = (kind, at.Rotation);
		}
		for ( int i = 0; i < layout.Mannequins.Length; i++ )
		{
			var dummy = layout.Mannequins[i];
			if ( !plan.Splits.TryGetValue( dummy.Model, out var split ) ) continue;
			var whole = Child( root, "Mannequin", dummy.At );
			GameObject Piece( GameObject on, int index )
			{
				if ( split[index].Length == 0 ) return null;
				var name = $"{dummy.Model}_{index}";
				if ( !_boards.TryGetValue( name, out var model ) ) _boards[name] = model = Create( game, name, split[index], true );
				var piece = Child( on, name, dummy.At );
				Show( piece, model, true );
				return piece;
			}
			var body = Child( whole, "Body", dummy.At );
			Piece( body, 1 );
			if ( dummy.Blocks is { Length: > 0 } ) AddClips( Child( body, "Clip", dummy.BlocksAt ), $"mannequin_{i}", dummy.Blocks );
			var looks = whole.AddComponent<Mannequin>();
			(looks.Index, looks.Rest, looks.Head) = (i, body, Piece( whole, 0 ));
			if ( looks.Head.IsValid() ) looks.Head.AddComponent<MannequinHead>().Index = i;
		}
		foreach ( var at in layout.Deposits ) Child( root, "Bank", new Transform( at ) ).AddComponent<BankCounter>();
		foreach ( var at in layout.Withdrawals ) Child( root, "Bank", new Transform( at ) ).AddComponent<BankCounter>().GivesBack = true;
		foreach ( var at in layout.Lockers ) Child( root, "Weapon Locker", new Transform( at ) ).AddComponent<WeaponLocker>();
		for ( int i = 0; i < layout.Tubes.Length; i++ )
		{
			if ( !plan.Splits.TryGetValue( layout.Tubes[i].Model, out var split ) ) continue;
			var whole = Child( root, "Number Tube", layout.Tubes[i].At );
			GameObject Piece( int index )
			{
				if ( split[index].Length == 0 ) return null;
				var name = $"{layout.Tubes[i].Model}_{index}";
				if ( !_boards.TryGetValue( name, out var model ) ) _boards[name] = model = Create( game, name, split[index], false );
				var piece = Child( whole, name, layout.Tubes[i].At );
				Show( piece, model, false );
				return piece;
			}
			Piece( 10 );
			var tube = whole.AddComponent<NumberTube>();
			(tube.Index, tube.Digits) = (i, Enumerable.Range( 0, 10 ).Select( Piece ).ToArray());
		}
	}

	static ModelPiece[] Only( ModelPiece[] pieces, int[] parts, int part )
	{
		var others = Enumerable.Range( 0, parts.Length ).Where( x => parts[x] != part ).ToArray();
		return pieces.Select( x => x.Without( others )?.Still() ).Where( x => x is not null ).ToArray();
	}

	(Dictionary<string, ModelPiece[][]>, Dictionary<Device, (RideModel, ModelPiece[], Vector3)>) ReadBuilds( Zone zone, MapLayout layout )
	{
		var splits = new Dictionary<string, ModelPiece[][]>();
		var gears = new Dictionary<Device, (RideModel, ModelPiece[], Vector3)>();
		foreach ( var build in layout.Builds )
		{
			if ( build.Model is null || !zone.Assets.Models.TryGetValue( build.Model, out var model ) || ModelPiece.Read( zone, model ) is not { Length: > 0 } pieces ) continue;
			pieces = WithoutScraps( model.Bones, pieces );
			var parts = PartsOf( model.Bones, build.Parts.Select( x => x.Socket ).ToArray() );
			splits[build.Id] = Enumerable.Range( 0, build.Parts.Length ).Append( -1 ).Select( x => Only( pieces, parts, x ) ).ToArray();
		}
		foreach ( var name in layout.Mannequins.Select( x => x.Model ).Distinct() )
			if ( zone.Assets.Models.TryGetValue( name, out var dummy ) && ModelPiece.Read( zone, dummy ) is { Length: > 0 } limbs )
			{
				var parts = PartsOf( dummy.Bones, dummy.Bones.Select( x => x.Name ).Where( x => x.Contains( "head", StringComparison.OrdinalIgnoreCase ) ).Take( 1 ).ToArray() );
				splits[name] = [Only( limbs, parts, 0 ), Only( limbs, parts, -1 )];
			}
		foreach ( var name in layout.Tubes.Select( x => x.Model ).Distinct() )
			if ( zone.Assets.Models.TryGetValue( name, out var tubes ) && ModelPiece.Read( zone, tubes ) is { Length: > 0 } glass )
			{
				var parts = PartsOf( tubes.Bones, Enumerable.Range( 0, 10 ).Select( x => $"J_{x}" ).ToArray() );
				splits[name] = Enumerable.Range( 0, 10 ).Append( -1 ).Select( x => Only( glass, parts, x ) ).ToArray();
			}
		foreach ( var gear in layout.Builds.Select( x => x.Device ).Distinct() )
		{
			if ( Gears.ModelOf( gear ) is not { } name || !zone.Assets.Models.TryGetValue( name, out var model ) || ModelPiece.Read( zone, model ) is not { Length: > 0 } pieces ) continue;
			var clips = zone.Assets.Animations.Values.Where( x => Gears.ClipsOf( gear ) is { } start && x.Name.StartsWith( start ) ).ToDictionary( x => x.Name, x => (AnimationRig.FramesOf( zone, x, model.Bones ), x.FrameRate) );
			ModelPiece[] top = null;
			var pivot = Vector3.Zero;
			if ( Gears.TopOf( gear ) is { } aims )
			{
				var parts = PartsOf( model.Bones, [aims] );
				top = Only( pieces, parts, 0 );
				pieces = Only( pieces, parts, -1 );
				pivot = PlaceOf( model.Bones, Array.FindIndex( model.Bones, x => x.Name == aims ) ).Position;
			}
			gears[gear] = (new( model.Bones, pieces, clips ), top, pivot);
		}
		return (splits, gears);
	}

	static Transform PlaceOf( ZoneBone[] bones, int bone )
	{
		var at = global::Transform.Zero;
		for ( ; bone >= 0; bone = bones[bone].Parent )
			at = new Transform( new Vector3( bones[bone].X, bones[bone].Y, bones[bone].Z ), new Rotation( bones[bone].Qx, bones[bone].Qy, bones[bone].Qz, bones[bone].Qw ) ).ToWorld( at );
		return at;
	}

	GearLook Create( GameMount game, Device gear, (RideModel Model, ModelPiece[] Top, Vector3 Pivot) source )
	{
		var builder = Model.Builder.WithName( $"mount://{GameMount.Id}/maps/{Map}/gear_{gear}.vmdl" );
		bool moves = source.Model.Clips.Count > 0;
		if ( moves ) ModelLoader.AddBones( builder, source.Model.Bones );
		foreach ( var (name, (frames, rate)) in source.Model.Clips )
		{
			var clip = builder.AddAnimation( name, rate );
			foreach ( var frame in frames ) clip.AddFrame( frame );
		}
		foreach ( var piece in source.Model.Pieces ) builder.AddMesh( (moves ? piece : piece.Still()).ToMesh( game.Materials ) );
		var model = builder.Create();
		_models.Add( model );
		return new( model, source.Model.Clips.ToDictionary( x => x.Key, x => (x.Value.Frames.Length - 1) / x.Value.Rate ), source.Model.Pieces.Select( x => x.Bounds ).Aggregate( ( a, b ) => a.AddBBox( b ) ),
			source.Top is { Length: > 0 } top ? Create( game, $"gear_{gear}_top", top.Select( x => x.MovedBy( -source.Pivot ) ).ToArray(), false ) : null, source.Pivot );
	}

	void PutUpBuilds( GameMount game, Plan plan, GameObject root )
	{
		foreach ( var build in plan.Layout.Builds )
			foreach ( var part in build.Parts )
			{
				if ( !plan.Shapes.ContainsKey( part.Model ) ) continue;
				var thing = PutUp( game, plan, root, part.Model, part.Spots[0] );
				var loose = thing.AddComponent<LoosePart>();
				(loose.Shape, loose.Part, loose.Plan) = (thing.GetComponent<ModelRenderer>(), part, build);
			}
		foreach ( var place in plan.Layout.Builds.SelectMany( x => x.Benches ).DistinctBy( x => x.Id ) )
		{
			var whole = Child( root, place.Id, place.At );
			var bench = whole.AddComponent<WorkBench>();
			bench.Views = plan.Layout.Builds.Where( x => x.Benches.Any( y => y.Id == place.Id ) ).Select( x =>
			{
				GameObject Piece( int index )
				{
					if ( !plan.Splits.TryGetValue( x.Id, out var split ) )
						return index < x.Parts.Length && x.Parts[index].Built is { } at ? PutUp( game, plan, whole, x.Parts[index].Model, at ) : null;
					if ( split[index].Length == 0 ) return null;
					var name = $"{x.Id}_{index}";
					if ( !_boards.TryGetValue( name, out var model ) ) _boards[name] = model = Create( game, name, split[index], false );
					var piece = Child( whole, name, place.At );
					Show( piece, model, false );
					return piece;
				}
				return new BenchView( x, x.Parts.Select( ( _, i ) => Piece( i ) ).ToArray(), Piece( x.Parts.Length ) );
			} ).ToArray();
			bench.Plan = place;
		}
	}
}
