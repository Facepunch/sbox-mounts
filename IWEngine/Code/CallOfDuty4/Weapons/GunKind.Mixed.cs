using IWEngine.CallOfDuty4.Formats;

namespace IWEngine.CallOfDuty4;

// Guns with several attachments at once, which the game doesn't have. Its launchers and silencers are on models of
// their own, so what else goes on is taken from the model that has it
sealed partial class GunKind
{
	/// <summary>Something from another version's model.</summary>
	/// <param name="Bones">Only what hangs on these, or null for all of it.</param>
	sealed record Part( string Zone, ZoneModel Model, Func<ZoneMaterial, bool> Has, string[] Bones )
	{
		public IEnumerable<ModelPiece> Take( GameMount host, ZoneBone[] onto )
		{
			var (own, map, hidden) = (Model.Bones, new int[Model.Bones.Length], new bool[Model.Bones.Length]);
			for ( int i = 0; i < own.Length; i++ )
			{
				int parent = own[i].Parent, same = Array.FindIndex( onto, x => x.Name.Equals( own[i].Name, StringComparison.OrdinalIgnoreCase ) );
				map[i] = same >= 0 ? same : parent < 0 ? 0 : map[parent];
				hidden[i] = Bones is not null && !Bones.Contains( own[i].Name, StringComparer.OrdinalIgnoreCase ) && (parent < 0 || hidden[parent]);
			}
			return ModelPiece.Read( host.GetZone( Zone ), Model ).Where( x => Has( x.Material ) ).Select( x => x.Fit( global::Transform.Zero, map, hidden ) ).Where( x => x is not null );
		}
	}

	/// <summary>The animations that bring the sights to the eye and back.</summary>
	static int[] AimSlots => [31, 32];

	Part[] _grafts = [], _outsideGrafts = [];
	bool _losesIron;
	ModelPiece[] _worldGrafts => _outsideGrafts.Length == 0 ? [] : _outsideGrafts.SelectMany( x => x.Take( _host, _world.Bones ) ).ToArray();

	static bool IsIron( ZoneMaterial material ) => material?.Name.Contains( "ironsight" ) == true;
	static bool IsSilencer( ZoneMaterial material ) => material?.Name.Contains( "suppressor" ) == true;

	/// <summary>Everything that fits together on each gun.</summary>
	static IEnumerable<GunKind> MixAll( GunParts parts, GunKind[] guns )
	{
		var known = guns.ToDictionary( x => x.Id );
		foreach ( var usual in guns.Where( x => x.Sort == GunSort.Guns && x.Id.EndsWith( Multiplayer ) ) )
		{
			var gun = usual.Id[..^Multiplayer.Length];
			var single = Kit.AllExtras.Where( x => known.ContainsKey( Kit.FullName( gun, x ) ) ).ToArray();
			for ( int set = 1; set < 1 << single.Length; set++ )
			{
				var wanted = single.Where( ( _, i ) => (set >> i & 1) == 1 ).ToArray();
				if ( wanted.Length > 1 && !wanted.Any( x => wanted.Any( y => x != y && !Kit.Fits( x, y ) ) ) && Mix( parts, usual, Kit.FullName( gun, Kit.Join( wanted ) ), wanted.ToDictionary( x => x, x => known[Kit.FullName( gun, x )] ) ) is { } made ) yield return made;
			}
		}
	}

	static GunKind Mix( GunParts parts, GunKind usual, string name, Dictionary<string, GunKind> with )
	{
		(string Zone, ZoneModel Model) modelOf( string model ) => parts.Models.GetValueOrDefault( model );
		var sight = with.GetValueOrDefault( "reflex" ) ?? with.GetValueOrDefault( "acog" );
		var silencer = with.GetValueOrDefault( "silencer" );
		var (outside, inside) = silencer is null ? default : (modelOf( silencer.Weapon.WorldModel ), modelOf( silencer.Weapon.ViewModel ));
		// Some have a barrel of its own instead of something to put on, and are held in another way that no sight is made for
		bool loose = inside.Model?.Surfaces.Any( x => IsSilencer( x.Material ) ) == true;
		var body = with.GetValueOrDefault( "gl" ) ?? with.GetValueOrDefault( "grip" ) ?? sight ?? usual;
		if ( silencer is not null && !loose ) return null;

		var weapon = body.Weapon.With( name, usual.Weapon, with.Values.Where( x => x != body ).Select( x => x.Weapon ) );
		var (grafts, outsides) = (new List<Part>(), new List<Part>());
		bool losesIron = false;
		if ( sight is not null && body.Weapon.ViewModel != usual.Weapon.ViewModel )
		{
			var (own, of) = (modelOf( body.Weapon.ViewModel ), modelOf( usual.Weapon.ViewModel ));
			var iron = sight.Weapon.HiddenBones.Except( usual.Weapon.HiddenBones ).ToArray();
			losesIron = own.Model.Surfaces.Any( x => IsIron( x.Material ) );
			// The old sights would be in the way
			if ( iron.Length > 0 && !losesIron && !iron.All( x => own.Model.Bones.Any( y => y.Name.Equals( x, StringComparison.OrdinalIgnoreCase ) ) ) ) return null;
			grafts.Add( new( of.Zone, of.Model, _ => true, usual.Weapon.HiddenBones.Except( sight.Weapon.HiddenBones ).ToArray() ) );
		}
		if ( sight is not null && body != sight )
		{
			weapon.Animations = weapon.Animations.ToArray();
			foreach ( int slot in AimSlots ) weapon.Animations[slot] = sight.Weapon.Animations[slot];
		}
		if ( silencer is not null )
		{
			grafts.Add( new( inside.Zone, inside.Model, IsSilencer, null ) );
			if ( outside.Model is not null ) outsides.Add( new( outside.Zone, outside.Model, IsSilencer, null ) );
		}
		return new()
		{
			_grafts = grafts.ToArray(),
			_outsideGrafts = outsides.ToArray(),
			_losesIron = losesIron,
			_camos = body._camos,
			_host = body._host,
			Weapon = weapon,
			Title = $"{usual.Title} {string.Join( " + ", with.Keys.Select( x => Extras[x] ) )}",
			Clips = GunClip.FindAll( weapon, parts ),
			_aim = GunClip.FindAim( weapon, parts ),
			Tracer = body.Tracer,
			Sort = GunSort.Attachments,
			_view = body._view,
			_viewParts = body._viewParts,
			_blade = body._blade,
			_world = body._world,
			_worldPieces = body._worldPieces,
			WorldBounds = body.WorldBounds,
			WorldMuzzle = body.WorldMuzzle
		};
	}
}
