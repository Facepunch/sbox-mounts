using IWEngine.ModernWarfare2.Formats;

namespace IWEngine.ModernWarfare2;

/// <summary>
/// What all variants of a gun share: its models and animations. The game makes a weapon of its own for every pair of
/// attachments, but they are all in one model, of which each weapon hides what it doesn't have.
/// </summary>
sealed class GunFrame
{
	/// <summary>What guns are attached to.</summary>
	const string HandBone = "tag_weapon", KnifeBone = "tag_knife_attach";

	readonly GameMount _host;
	readonly string _view, _knife;
	readonly (string Zone, ZoneModel Model) _arms, _blade;
	readonly Dictionary<int, (string Zone, ZoneModel Model)> _views = [], _worlds = [];
	/// <summary>Everything that some variant hides, and what the first one does.</summary>
	readonly List<string> _options = [];
	readonly HashSet<string> _usual;
	readonly Dictionary<string, (string Zone, ZoneAnimation Animation)> _clips = new( StringComparer.OrdinalIgnoreCase );
	readonly Dictionary<string, (string Name, string[] Clips)> _graphs = [];
	readonly System.Collections.Concurrent.ConcurrentDictionary<string, AnimTrack[]> _tracks = new( StringComparer.OrdinalIgnoreCase );
	bool _hasKnife;

	public string Id { get; }
	/// <summary>The bones of the arms, the gun and the knife, which the animations move all at once.</summary>
	public GunSkeleton View { get; }
	/// <summary>Where the eye is among the bones: not at zero, but as high above it as when someone stands.</summary>
	public Vector3 Eye => View.PlaceOf( "tag_view" ).Position;
	public GunSkeleton World { get; }
	public GunSkeleton Blade { get; }
	public BBox WorldBounds { get; }

	public static string KeyOf( ZoneWeapon weapon ) => $"{weapon.ViewModel}|{weapon.WorldModel}|{weapon.KnifeModel}".ToLowerInvariant();

	/// <returns>Null when the installation lacks something.</returns>
	public static GunFrame Make( GameMount host, GunParts parts, string id, ZoneWeapon weapon, string bone = HandBone ) =>
		parts.Models.TryGetValue( GunKind.Arms, out var arms ) && parts.Models.TryGetValue( weapon.ViewModel, out var view ) && parts.Models.TryGetValue( weapon.WorldModel, out var world ) ? new( host, parts, id, weapon, bone, arms, view, world ) : null;

	GunFrame( GameMount host, GunParts parts, string id, ZoneWeapon weapon, string bone, (string, ZoneModel) arms, (string, ZoneModel Model) view, (string, ZoneModel Model) world )
	{
		(_host, Id, _view, _knife, _arms) = (host, id, weapon.ViewModel, weapon.KnifeModel, arms);
		_usual = weapon.HiddenBones.ToHashSet( StringComparer.OrdinalIgnoreCase );
		View = new GunSkeleton().Add( GunKind.Arms, _arms.Model.Bones, null ).Add( _view, view.Model.Bones, bone );
		World = new GunSkeleton().Add( weapon.WorldModel, world.Model.Bones, null );
		WorldBounds = parts.BoundsOf( weapon.WorldModel );
		if ( _knife is not null && parts.Models.TryGetValue( _knife, out _blade ) )
		{
			_hasKnife = true;
			// It moves with the gun's animations, but is a model of its own that's only there while it's used
			View.AddBones( _blade.Model.Bones, KnifeBone );
			Blade = new GunSkeleton().Add( GunKind.Arms, _arms.Model.Bones, null ).Add( _knife, _blade.Model.Bones, KnifeBone );
		}
		for ( int i = 0; i < weapon.ViewModels.Length; i++ )
		{
			if ( i > 0 && (weapon.ViewModels[i] is not { } other || other.Equals( _view, StringComparison.OrdinalIgnoreCase )) ) continue;
			if ( weapon.ViewModels[i] is { } mine && parts.Models.TryGetValue( mine, out var near ) ) _views[i] = near;
			if ( weapon.WorldModels.ElementAtOrDefault( i ) is { } outside && parts.Models.TryGetValue( outside, out var far ) ) _worlds[i] = far;
		}
	}

	/// <summary>One more weapon made of it.</summary>
	/// <returns>What its animation graph is called.</returns>
	public string Join( ZoneWeapon weapon, IEnumerable<GunClip> clips )
	{
		foreach ( var bone in weapon.HiddenBones ) if ( !_options.Contains( bone, StringComparer.OrdinalIgnoreCase ) ) _options.Add( bone );
		var names = clips.Select( x => x.Name ).Distinct( StringComparer.OrdinalIgnoreCase ).ToArray();
		foreach ( var clip in clips ) _clips.TryAdd( clip.Name, (clip.Zone, clip.Source) );
		var key = string.Join( '|', names.Order() );
		if ( !_graphs.TryGetValue( key, out var graph ) ) _graphs[key] = graph = ($"graph{_graphs.Count}", names);
		return Url( graph.Name, "ag" );
	}

	public bool HasCamo( int number ) => number > 0 && _views.ContainsKey( number );
	string Path( string name ) => $"weapons/{Id}/{name}";
	string Url( string name, string extension ) => $"mount://{GameMount.Id}/{Path( name )}.{extension}";
	public string ViewPath( int camo ) => Url( HasCamo( camo ) ? $"view{camo}" : "view", "vmdl" );
	public string WorldPath( int camo ) => Url( camo > 0 && _worlds.ContainsKey( camo ) ? $"world{camo}" : "world", "vmdl" );
	public string BladePath => _hasKnife ? Url( "blade", "vmdl" ) : null;
	string SkeletonPath => Url( "skeleton", "skel" );

	public void Register( MountContext context )
	{
		foreach ( int camo in _views.Keys ) context.Add( ResourceType.Model, Path( camo > 0 ? $"view{camo}" : "view" ), new Loader( this, () => ReadView( camo ), View ) );
		foreach ( int camo in _worlds.Keys ) context.Add( ResourceType.Model, Path( camo > 0 ? $"world{camo}" : "world" ), new Loader( this, () => ReadWorld( camo ), World, true ) );
		if ( _hasKnife ) context.Add( ResourceType.Model, Path( "blade" ), new Loader( this, ReadBlade, Blade ) );
		context.Add( ResourceType.AnimationSkeleton, Path( "skeleton" ), new SkeletonLoader( this ) );
		foreach ( var name in _clips.Keys ) context.Add( ResourceType.AnimationClip, Path( name ), new ClipLoader( this, name ) );
		// The game goes straight into an action, but drifts back to rest
		foreach ( var (name, clips) in _graphs.Values )
			context.Add( ResourceType.AnimationGraph, Path( name ), new ClipGraph( SkeletonPath, clips.Select( x => (x, Url( x, "anim" )) ).ToArray(), x => GunClip.IsRest( x ) ? 0.2f : 0.05f, () => { foreach ( var clip in clips ) Tracks( clip ); } ) );
	}

	/// <summary>Read a model on a worker thread, as the engine's own load would hold up the game.</summary>
	public async Task<Model> LoadAsync( string path )
	{
		if ( path is null ) return null;
		if ( ResourceLibrary.Get<Model>( path ) is null && Sandbox.Mounting.Directory.Get( GameMount.Id )?.GetByPath( path ) is Loader loader )
		{
			await GameTask.RunInThreadAsync( loader.Prepare );
			await GameTask.MainThread();
		}
		return await Model.LoadAsync( path );
	}

	/// <summary>Show only the attachments that a weapon has.</summary>
	public void Dress( ModelRenderer renderer, ZoneWeapon weapon )
	{
		if ( !renderer.IsValid() || !renderer.Model.IsValid() ) return;
		foreach ( var option in _options ) renderer.SetBodyGroup( option, weapon.HiddenBones.Contains( option, StringComparer.OrdinalIgnoreCase ) == _usual.Contains( option ) ? 0 : 1 );
	}

	/// <summary>A part of a model that can be missing, by the bone it's on, or null for what is always there.</summary>
	readonly record struct Bit( string Option, ModelPiece Piece );

	Bit[] ReadView( int camo ) => _views.TryGetValue( camo, out var own ) ? Take( View, _view, own ) : [];
	Bit[] ReadWorld( int camo ) => _worlds.TryGetValue( camo, out var own ) ? Take( World, World.Parts[0].Model, own ) : [];
	Bit[] ReadBlade() => Take( Blade, _knife, _blade );

	Bit[] Take( GunSkeleton skeleton, string name, (string Zone, ZoneModel Model) from )
	{
		var part = skeleton.Parts.First( x => x.Model == name );
		var (bones, shown) = (from.Model.Bones, new bool[from.Model.Bones.Length]);
		// Everything that hangs on something goes with it
		var options = new string[bones.Length];
		for ( int i = 0; i < bones.Length; i++ ) options[i] = _options.Find( x => x.Equals( bones[i].Name, StringComparison.OrdinalIgnoreCase ) ) ?? (bones[i].Parent < 0 ? null : options[bones[i].Parent]);
		return ModelPiece.Read( _host.GetZone( from.Zone ), from.Model ).Select( x => new Bit( options[x.FirstBone], x.Fit( part.Place, part.Bones, shown ) ) ).Where( x => x.Piece is not null ).ToArray();
	}

	public AnimTrack[] Tracks( string clip ) => _clips.TryGetValue( clip, out var found ) ? Tracks( found.Zone, found.Animation ) : [];
	public AnimTrack[] Tracks( string zone, ZoneAnimation animation ) => _tracks.GetOrAdd( animation.Name, _ => AnimReader.Read( _host.GetZone( zone ), animation ) );

	sealed class Loader( GunFrame frame, Func<Bit[]> read, GunSkeleton skeleton, bool solid = false ) : ResourceLoader<GameMount>
	{
		Bit[] _ready;

		public void Prepare()
		{
			var bits = read();
			foreach ( var bit in bits ) Host.Materials.Prepare( bit.Piece.Material );
			_ready = bits;
		}

		protected override object Load()
		{
			var bits = _ready ?? read();
			_ready = null;
			if ( bits.Length == 0 ) return null;
			var builder = Model.Builder.WithName( Path );
			ModelShapes.AddBones( builder, skeleton.Bones.Places() );
			// The engine counts choices in the order that they come in. One of them is nothing, and a mesh without a group would make all of them show at once
			foreach ( var bit in bits.Where( x => x.Option is null ) ) builder.AddMesh( bit.Piece.ToMesh( Host.Materials ), "gun", 0 );
			foreach ( var group in bits.Where( x => x.Option is not null ).GroupBy( x => x.Option ) )
			{
				bool usual = frame._usual.Contains( group.Key );
				if ( usual ) builder.AddMesh( bits[0].Piece.Speck().ToMesh( Host.Materials ), group.Key, 0 );
				foreach ( var bit in group ) builder.AddMesh( bit.Piece.ToMesh( Host.Materials ), group.Key, usual ? 1 : 0 );
				if ( !usual ) builder.AddMesh( bits[0].Piece.Speck().ToMesh( Host.Materials ), group.Key, 1 );
			}
			if ( solid ) ModelShapes.AddShape( builder, bits.Where( x => x.Option is null || !frame._usual.Contains( x.Option ) ).Select( x => x.Piece ).ToArray() );
			return builder.Create();
		}
	}

	sealed class SkeletonLoader( GunFrame frame ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildSkeleton( frame.View.Bones, Path );
	}

	sealed class ClipLoader( GunFrame frame, string name ) : ResourceLoader<GameMount>
	{
		protected override object Load() => AnimationRig.BuildClip( frame.View.Bones, frame.SkeletonPath, frame._clips[name].Animation, frame.Tracks( name ), Path );
	}
}
