using System;
using System.Runtime.CompilerServices;
using EvolutionEngine.Formats;

namespace EvolutionEngine;

/// <summary>
/// What a weapon shows between its muzzle and what it hits. Many guns have a streak in their muzzle flash that flies
/// along, some a beam, and the crossbows shoot a bolt. Shotguns show nothing.
/// </summary>
internal sealed class FxTracerInfo
{
	/// <summary>How long a frame is that a streak seems to be drawn over. The game's data doesn't have it.</summary>
	const float Exposure = 1 / 30f;

	/// <summary>The lists of what an effect creates.</summary>
	static readonly string[] CreatorKeys = ["AutoSimChildren", "CreatedTypes"];
	static readonly ConditionalWeakTable<FxData, FxTracerInfo> Tracers = new();

	/// <summary>The effect of a beam from the muzzle to the hit, or null.</summary>
	public string Beam { get; private init; }

	/// <summary>The model of a bolt, or null.</summary>
	public Model Model { get; private init; }
	public float ModelScale { get; private init; }
	/// <summary>What the bolt leaves behind, and where on the bolt that is.</summary>
	public IReadOnlyList<(string Path, Transform Place)> Attached { get; private init; } = [];
	/// <summary>How long the bolt stays in what it hits, in seconds.</summary>
	public (float Min, float Max) EmbedTime { get; private init; }

	/// <summary>Of a streak. Null for a beam or a bolt.</summary>
	public Material Material { get; private init; }
	public (Color A, Color B) Colors { get; private init; }
	/// <summary>In inches.</summary>
	public (float Min, float Max) Width { get; private init; }
	/// <summary>How long a streak is for its speed.</summary>
	public (float Min, float Max) Stretch { get; private init; }
	/// <summary>How long a streak flies at most, in seconds, and when in that time it fades.</summary>
	public (float Min, float Max) Life { get; private init; }
	public (float In, float Out) Fade { get; private init; }
	/// <summary>How far from the muzzle a streak starts, in inches.</summary>
	public float Start { get; private init; }
	/// <summary>The chance that a shot has a streak.</summary>
	public float Probability { get; private init; } = 1;

	/// <summary>In inches per second. Beams have none.</summary>
	public (float Min, float Max) Speed { get; private init; }

	/// <summary>The time until a shot is at what it hits, in seconds. Only a bolt is visibly later than the shot.</summary>
	public float FlightTime( float distance ) => Model is not null ? distance / Speed.Max : 0;

	/// <summary>Returns null when the weapon shows nothing, or something that flies as an object of its own.</summary>
	/// <param name="weaponPath">The weapon's entry in Packages.bin.</param>
	public static FxTracerInfo Read( WarframeMount mount, string weaponPath )
	{
		if ( mount?.Effects?.Find( weaponPath ) is not { } weapon ) return null;
		if ( !Tracers.TryGetValue( weapon, out var tracer ) ) Tracers.Add( weapon, tracer = Find( mount, weapon ) ?? new() );
		return tracer.Beam is null && tracer.Model is null && tracer.Material is null ? null : tracer;
	}

	static FxTracerInfo Find( WarframeMount mount, FxData weapon )
	{
		var (folder, modes) = weapon.List( "Behaviors" );
		var projectile = modes.FirstOrDefault()?.Children.Select( x => x["projectileType"]?.Value ).FirstOrDefault( PropertyNode.IsSet );
		if ( projectile is not null ) return ReadBolt( mount, mount.Effects.Find( PackagesBin.ResolvePath( folder, projectile ) ) );

		(folder, var hands) = weapon.List( "THIRD_PERSON_ATTACHMENT" );
		var type = hands.FirstOrDefault( x => x.Name == "MAIN_HAND" )?["Type"]?.Value;
		if ( !PropertyNode.IsSet( type ) || mount.Effects.Find( PackagesBin.ResolvePath( folder, type ) ) is not { } attachment ) return null;
		(folder, var beam) = attachment.List( "TracerBeamChild" );
		if ( beam.FirstOrDefault( x => x.Name == "Type" )?.Value is { } path && PropertyNode.IsSet( path ) ) return new() { Beam = PackagesBin.ResolvePath( folder, path ) };
		return FindStreak( mount, attachment, 0 ) is { } streak ? ReadStreak( mount, streak ) : null;
	}

	/// <summary>The streak is somewhere in what the muzzle flash creates.</summary>
	static FxData FindStreak( WarframeMount mount, FxData effect, int depth )
	{
		const int deepest = 3;
		if ( effect is null || depth > deepest ) return null;
		if ( effect.Text( "Shape" ) == "SH_TRACER" ) return effect;
		foreach ( var key in CreatorKeys )
		{
			var (folder, children) = effect.List( key );
			foreach ( var child in children )
				if ( child["Type"]?.Value is { } type && PropertyNode.IsSet( type ) && FindStreak( mount, mount.Effects.Find( PackagesBin.ResolvePath( folder, type ) ), depth + 1 ) is { } streak ) return streak;
		}
		return null;
	}

	static FxTracerInfo ReadStreak( WarframeMount mount, FxData data )
	{
		const float inches = ModelLoader.InchesPerMeter;
		var speed = data.Range( "Speed" );
		if ( speed.Min <= 0 || data.Link( "Material" ) is not { } path ) return null;
		var (width, aspect) = (data.Range( "Size" ), data.Range( "Aspect", 1, 1 ));
		var color = FxData.ColorOf( data.Numbers( "ColorMin" ) ) ?? Color.White;
		return new()
		{
			Material = FxMaterials.Create( mount, path, data.MaterialParams() ),
			Colors = (color, FxData.ColorOf( data.Numbers( "ColorMax" ) ) ?? color),
			Width = (width.Min * inches, width.Max * inches),
			Stretch = (aspect.Min * Exposure, aspect.Max * Exposure),
			Life = data.Range( "Life", 1, 1 ),
			Fade = data.Range( "FadeInOut", 0, 1 ),
			Start = FxSpace.Position( data.Numbers( "LocalPosition" ) ).Length,
			Probability = data.Number( "BurstProbability", 1 ),
			Speed = (speed.Min * inches, speed.Max * inches)
		};
	}

	static FxTracerInfo ReadBolt( WarframeMount mount, FxData data )
	{
		// The Sandbox game shoots what explodes as an object.
		if ( data is null || data.Is( "ExplodeOnImpact" ) || data.Number( "KinematicInitialSpeed" ) is not (> 0 and var speed) ) return null;
		if ( data.Link( "Mesh" ) is not { } mesh || !mount.ModelHeaders.Contains( mesh ) ) return null;
		var (folder, children) = data.List( "AutoSimChildren" );
		var attached = new List<(string, Transform)>();
		foreach ( var child in children )
		{
			if ( child["Type"]?.Value is not { } type || !PropertyNode.IsSet( type ) ) continue;
			var path = PackagesBin.ResolvePath( folder, type );
			if ( mount.Effects.Find( path ) is not { Kind: not FxKind.Unknown } ) continue;
			attached.Add( (path, new Transform( FxSpace.Position( FxData.NumbersOf( child["LocalPosition"] ) ), FxSpace.Turn( FxData.NumbersOf( child["LocalRotation"] ) ) )) );
		}
		speed *= ModelLoader.InchesPerMeter;
		return new()
		{
			Model = Model.Load( $"mount://{mount.Ident}{mesh}.vmdl" ),
			ModelScale = data.Number( "MeshScale", 1 ),
			Attached = attached,
			EmbedTime = data.Range( "EmbedTime" ),
			Speed = (speed, speed)
		};
	}
}

/// <summary>A streak or a bolt that flies from a muzzle to what was hit. Only for the player at this computer, like all effects.</summary>
public sealed class FxTracer : Component
{
	/// <summary>A streak gets this wide for each inch to the camera, because it would flicker when it is thinner than a pixel.</summary>
	const float LeastWidth = 0.0012f;

	FxTracerInfo _info;
	FxBeamStrip _strip;
	Vector3 _from, _direction;
	float _distance, _born, _speed, _width, _length, _life;
	Color _color;
	readonly List<FxPlayer> _attached = [];
	float? _embedded;
	GameObject _struck;
	Transform _place;

	/// <summary>Shows a shot. The info comes from <see cref="FxTracerInfo.Read"/>, and nothing happens without it.</summary>
	/// <param name="to">What the shot hits, or the end of its range.</param>
	/// <param name="longest">The most time that a bolt takes to get there, in seconds. It flies faster when it has to.</param>
	internal static void Play( Scene scene, FxTracerInfo info, Vector3 from, Vector3 to, float longest = float.PositiveInfinity )
	{
		if ( info is null || !scene.IsValid() || Application.IsDedicatedServer || from.AlmostEqual( to ) ) return;
		var place = new Transform( from, Rotation.LookAt( to - from ) );
		if ( info.Beam is not null )
		{
			FxPlayer.Play( scene, info.Beam, place, to );
			return;
		}
		if ( Game.Random.Float() > info.Probability || info.Model is null && from.Distance( to ) <= info.Start ) return;

		using var _ = scene.Push();
		var host = new GameObject( true, "tracer" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden, WorldTransform = place };
		host.AddComponent<FxTracer>().Setup( info, from, to, longest );
	}

	void Setup( FxTracerInfo info, Vector3 from, Vector3 to, float longest )
	{
		_info = info;
		_direction = (to - from).Normal;
		_from = from + _direction * info.Start;
		_distance = _from.Distance( to );
		_born = Time.Now;
		_speed = Game.Random.Float( info.Speed.Min, info.Speed.Max );
		if ( info.Model is null )
		{
			_width = Game.Random.Float( info.Width.Min, info.Width.Max );
			_length = _speed * Game.Random.Float( info.Stretch.Min, info.Stretch.Max );
			_life = Game.Random.Float( info.Life.Min, info.Life.Max );
			_color = Color.Lerp( info.Colors.A, info.Colors.B, Game.Random.Float() );
			return;
		}
		_speed = MathF.Max( _speed, _distance / longest );
		var renderer = AddComponent<ModelRenderer>();
		renderer.Model = info.Model;
		WorldScale = info.ModelScale;
		var anchor = new FxAnchor( GameObject );
		foreach ( var (path, place) in info.Attached )
			if ( FxPlayer.Attach( anchor, path, offset: place ) is { } player ) _attached.Add( player );
	}

	protected override void OnDisabled()
	{
		_strip?.Delete();
		_strip = null;
	}

	protected override void OnUpdate()
	{
		if ( !Active || _info is null ) return;
		float age = Time.Now - _born, flown = age * _speed;
		if ( _info.Model is null )
		{
			// The end of a streak arrives later than its front.
			if ( age >= _life || flown - _length >= _distance ) GameObject.Destroy();
			return;
		}
		if ( _embedded is { } until )
		{
			// What it stuck to can be gone, or move.
			if ( Time.Now >= until || !_struck.IsValid() ) GameObject.Destroy();
			else WorldTransform = _struck.WorldTransform.ToWorld( _place );
			return;
		}
		WorldPosition = _from + _direction * MathF.Min( flown, _distance );
		if ( flown >= _distance ) Land();
	}

	void Land()
	{
		foreach ( var player in _attached )
			if ( player.IsValid() ) player.Finish();
		const float reach = 4;
		var end = WorldPosition;
		float time = Game.Random.Float( _info.EmbedTime.Min, _info.EmbedTime.Max );
		var hit = time > 0 ? Scene.Trace.Ray( end - _direction * reach, end + _direction * reach ).UseHitboxes().Run() : default;
		if ( !hit.Hit || !hit.GameObject.IsValid() )
		{
			GameObject.Destroy();
			return;
		}
		_struck = hit.GameObject;
		_place = _struck.WorldTransform.ToLocal( WorldTransform );
		_embedded = Time.Now + time;
	}

	protected override void OnPreRender()
	{
		if ( !Active || _info?.Material is null ) return;
		_strip ??= new( Scene.SceneWorld, _info.Material );
		_strip.Begin();
		float age = Time.Now - _born, flown = age * _speed;
		float front = MathF.Min( flown, _distance ), back = MathF.Max( flown - _length, 0 );
		if ( front > back && age < _life )
		{
			var color = _color.WithAlpha( _color.a * FxBeamStrip.Envelope( age / _life, _info.Fade ) );
			var eye = Scene.Camera?.WorldPosition ?? _from;
			AddEdge( back );
			AddEdge( front );

			void AddEdge( float distance )
			{
				var center = _from + _direction * distance;
				var side = _direction.Cross( eye - center ).Normal * (MathF.Max( _width, center.Distance( eye ) * LeastWidth ) / 2);
				// The front of the texture is on its right.
				float u = 1 - (flown - distance) / _length;
				_strip.Add( center - side, center + side, new Vector2( u, 0 ), new Vector2( u, 1 ), color, u );
			}
		}
		_strip.End();
	}
}
