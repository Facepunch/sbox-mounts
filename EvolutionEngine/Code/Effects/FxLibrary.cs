using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>What something that an effect creates moves along with.</summary>
internal enum FxAttach
{
	/// <summary>Stays where it is made.</summary>
	None,
	/// <summary>What creates it, or a bone of what that is attached to.</summary>
	Self,
	/// <summary>What the whole effect is attached to.</summary>
	Root,
	Camera
}

/// <summary>Something that an effect creates. Places are in the engine's space, times in seconds.</summary>
/// <param name="Effect">Null when it is only a sound.</param>
internal sealed record FxChild( FxData Effect, string Sound )
{
	public FxAttach Attach { get; init; }
	public string Bone { get; init; }
	public Vector3 Position { get; init; }
	public Rotation Rotation { get; init; } = Rotation.Identity;
	/// <summary>Position and rotation are along the axes of the world.</summary>
	public bool WorldAxes { get; init; }
	/// <summary>Whether it keeps its own rotation, whatever happens to what it is attached to.</summary>
	public readonly bool Upright = Effect?.Is( "IgnoreParentRotation" ) == true;
	/// <summary>It is at the bone of what creates it, without the offset from it.</summary>
	public bool OnlyBone { get; init; }
	public (float Min, float Max) Delay { get; init; }
	public (float Min, float Max) Life { get; init; }
	/// <summary>Whether it ends after its life. Otherwise it decides for itself.</summary>
	public bool Ends { get; init; }
	/// <summary>Whether it ends together with the effect that it belongs to.</summary>
	public bool EndsWithOwner { get; init; }
	/// <summary>From 0 to 1.</summary>
	public float Chance { get; init; } = 1;
	public (float Min, float Max) PositionDeviation { get; init; }
	/// <summary>In degrees.</summary>
	public (float Min, float Max) RotationDeviation { get; init; }
	public bool AnyRotation { get; init; }
	/// <summary>In inches per second.</summary>
	public (float Min, float Max) Push { get; init; }
	/// <summary>In radians per second.</summary>
	public (float Min, float Max) Spin { get; init; }
	public bool InheritsVelocity { get; init; }
	public float Scale { get; init; } = 1;
}

/// <summary>Everything that an effect creates when it starts.</summary>
internal sealed class FxCreation
{
	/// <summary>How far below an explosion the ground can be when the game doesn't say, in metres.</summary>
	const float SurfaceReachDefault = 2;

	public FxChild[] Children { get; }
	/// <summary>Null when it creates them only once.</summary>
	public (float Min, float Max)? Interval { get; }
	/// <summary>Things that are pushed fly in any direction, instead of dropping.</summary>
	public bool Bursts { get; }
	/// <summary>How much the rotation deviates around each axis of the game.</summary>
	public Vector3 DeviationAxes { get; } = Vector3.Up;
	/// <summary>A hit effect for the ground below, or null.</summary>
	public string SurfaceHit { get; }
	public float SurfaceReach { get; }
	public string Sound { get; }

	public FxCreation( FxLibrary library, FxData data )
	{
		var children = new List<FxChild>();
		if ( data.Kind == FxKind.Spawner )
		{
			var (folder, created) = data.List( "CreatedTypes" );
			children.AddRange( created.Select( x => ReadCreated( library, folder, x ) ) );
			var mode = data.Text( "Mode" );
			if ( mode == "MULTI_SHOT" && data.Is( "IsAutoFire" ) ) Interval = data.Range( "AutoDelayRange", 5, 5 );
			Bursts = mode == "ONE_SHOT";
			if ( data.Numbers( "DeviationAxisScale" ) is { Length: 3 } axes ) DeviationAxes = FxSpace.Size( axes );
			SurfaceHit = data.Link( "SurfaceSpawnHitEffect" );
			SurfaceReach = data.Number( "SurfaceHitRaycastLength", SurfaceReachDefault ) * ModelLoader.InchesPerMeter;
			Sound = data.Link( "BurstSound" );
		}
		// Any effect can have these, such as the light and the flare of a muzzle flash.
		var (near, attached) = data.List( "AutoSimChildren" );
		children.AddRange( attached.Select( x => ReadAttached( library, near, x ) ) );
		var (beside, loose) = data.List( "FireAndForgetChildren" );
		children.AddRange( loose.Where( x => PropertyNode.IsSet( x.Value ) ).Select( x => new FxChild( library.Find( PackagesBin.ResolvePath( beside, x.Value ) ), null ) ) );
		Children = children.Where( x => x.Effect is { Kind: not FxKind.Unknown } || x.Sound is not null ).ToArray();
	}

	static FxChild ReadCreated( FxLibrary library, string folder, PropertyNode node ) => new( library.Find( PathOf( folder, node["Type"] ) ), PathOf( folder, node["Sound"] ) )
	{
		// Old entries have a number here.
		Attach = node["Attach"]?.Value switch { "SELF" or "1" => FxAttach.Self, "ROOT" => FxAttach.Root, "CAMERA" => FxAttach.Camera, _ => FxAttach.None },
		Bone = TextOf( node["AttachBone"] ),
		Position = FxSpace.Position( FxData.NumbersOf( node["LocalPosition"] ) ),
		Rotation = FxSpace.Turn( FxData.NumbersOf( node["LocalRotation"] ) ),
		WorldAxes = IsOn( node["WorldRotation"] ),
		OnlyBone = IsOn( node["InheritAttachBone"] ) && !IsOn( node["InheritAttachPosRot"] ),
		Delay = RangeOf( node["Delay"] ),
		Life = RangeOf( node["LifeSpan"], 30, 60 ),
		Ends = IsOn( node["AutoDestroy"] ),
		Chance = (node["Chance"]?.Number ?? 255) / 255,
		PositionDeviation = RangeOf( node["PositionDeviation"], scale: ModelLoader.InchesPerMeter ),
		RotationDeviation = RangeOf( node["RotationDeviation"] ),
		AnyRotation = IsOn( node["UseFullRandomRotation"] ),
		Push = RangeOf( node["Force"], scale: ModelLoader.InchesPerMeter ),
		Spin = RangeOf( node["Torque"] ),
		InheritsVelocity = IsOn( node["InheritVelocity"] )
	};

	static FxChild ReadAttached( FxLibrary library, string folder, PropertyNode node ) => new( library.Find( PathOf( folder, node["Type"] ) ), null )
	{
		Attach = IsOn( node["Attach"] ) ? FxAttach.Self : FxAttach.None,
		Bone = TextOf( node["BoneName"] ),
		Position = FxSpace.Position( FxData.NumbersOf( node["LocalPosition"] ) ),
		Rotation = FxSpace.Turn( FxData.NumbersOf( node["LocalRotation"] ) ),
		Life = (30, 60),
		EndsWithOwner = IsOn( node["DestroyWithOwner"] ),
		Chance = (node["Chance"]?.Number ?? 255) / 255,
		Scale = node["Scale"]?.Number ?? 1
	};

	static bool IsOn( PropertyNode node ) => node?.Number is { } number && number != 0;
	static string TextOf( PropertyNode node ) => PropertyNode.IsSet( node?.Value ) ? node.Value : null;
	static string PathOf( string folder, PropertyNode node ) => TextOf( node ) is { } path ? PackagesBin.ResolvePath( folder, path ) : null;
	static (float Min, float Max) RangeOf( PropertyNode node, float min = 0, float max = 0, float scale = 1 ) => node?.Range is { } range ? (range.Min * scale, range.Max * scale) : (min, max);
}

/// <summary>A mark that stays on a surface.</summary>
/// <param name="Life">In seconds.</param>
internal sealed record FxMark( FxData Projector, float Life, int MaxCount );

/// <summary>What a hit shows on each material of the game.</summary>
internal sealed class FxHit
{
	const string Default = "DEFAULT", EffectPrefix = "Create:", MarkPrefix = "Decal:";

	/// <summary>Null for a material on which there is none, which then doesn't get the default one.</summary>
	readonly Dictionary<string, FxData> _effects = [];
	readonly Dictionary<string, FxMark> _marks = [];
	readonly bool _alwaysAddDefault;
	readonly float _perSecond;
	float _second;
	int _count;

	/// <summary>From how far it can be seen, in inches. 0 is any distance.</summary>
	public float Reach { get; }

	public FxHit( FxLibrary library, PackagesBin packages, FxData data )
	{
		foreach ( var path in packages.Lineage( data.Path ) )
		{
			var folder = PackagesBin.FolderOf( path );
			foreach ( var node in PropertyNode.Parse( packages.ReadText( path ) ).Children )
			{
				if ( node.Name is null ) continue;
				if ( node.Name.StartsWith( EffectPrefix, System.StringComparison.Ordinal ) ) _effects.TryAdd( node.Name[EffectPrefix.Length..], Find( node ) );
				else if ( node.Name.StartsWith( MarkPrefix, System.StringComparison.Ordinal ) ) _marks.TryAdd( node.Name[MarkPrefix.Length..], MarkOf( Find( node ) ) );
			}

			FxData Find( PropertyNode node ) => PropertyNode.IsSet( node.Value ) ? library.Find( PackagesBin.ResolvePath( folder, node.Value ) ) : null;
		}
		_alwaysAddDefault = data.Is( "AlwaysAddDefault" );
		_perSecond = data.Number( "ThrottledPerSecond", 50 );
		Reach = data.Number( "CullingRadius" ) * ModelLoader.InchesPerMeter;

		FxMark MarkOf( FxData attributes )
			=> attributes is null || library.Find( attributes.Link( "DeferredProjector" ) ) is not { Kind: FxKind.Decal } projector ? null : new( projector, attributes.Number( "LifeSpan", 30 ), (int)attributes.Number( "MaxCount", 100 ) );
	}

	/// <summary>The game shows only so many each second.</summary>
	public bool TryUse()
	{
		if ( RealTime.Now - _second is >= 1 or < 0 ) (_second, _count) = (RealTime.Now, 0);
		return _count++ < _perSecond;
	}

	/// <param name="material">Such as METAL. Null is an unknown one.</param>
	/// <param name="always">What every material shows next to its own, or null.</param>
	public FxData For( string material, out FxData always )
	{
		var common = _effects.GetValueOrDefault( Default );
		var own = _effects.TryGetValue( material ?? Default, out var found ) ? found : common;
		always = _alwaysAddDefault && own != common ? common : null;
		return own;
	}

	public FxMark MarkFor( string material )
	{
		if ( material is null || (!_marks.ContainsKey( material ) && !_effects.ContainsKey( material )) ) material = Default;
		return _marks.GetValueOrDefault( material );
	}
}

/// <summary>The effects of the game by their entry in Packages.bin. Each is read once.</summary>
internal sealed class FxLibrary( WarframeMount mount )
{
	readonly Dictionary<string, FxData> _effects = [];
	readonly Dictionary<FxData, FxCreation> _creations = [];
	readonly Dictionary<FxData, FxDecalLook> _decals = [];
	readonly Dictionary<string, FxHit> _hits = [];

	/// <summary>Returns null when the game has no such effect.</summary>
	public FxData Find( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		if ( _effects.TryGetValue( path, out var effect ) ) return effect;
		return _effects[path] = mount.PackagesBin.Contains( path ) ? new( mount.PackagesBin, path ) : null;
	}

	/// <summary>What an effect creates.</summary>
	public FxCreation CreationOf( FxData effect )
	{
		if ( _creations.TryGetValue( effect, out var creation ) ) return creation;
		return _creations[effect] = new( this, effect );
	}

	/// <summary>Returns null when the game has no such hit effect.</summary>
	public FxHit Hit( string path )
	{
		if ( string.IsNullOrEmpty( path ) ) return null;
		if ( _hits.TryGetValue( path, out var hit ) ) return hit;
		return _hits[path] = Find( path ) is { Kind: FxKind.Hit } effect ? new( this, mount.PackagesBin, effect ) : null;
	}

	/// <summary>Returns null for a decal without a picture.</summary>
	public FxDecalLook DecalOf( FxData effect )
	{
		if ( _decals.TryGetValue( effect, out var look ) ) return look;
		return _decals[effect] = FxDecalLook.Read( mount, effect );
	}
}
