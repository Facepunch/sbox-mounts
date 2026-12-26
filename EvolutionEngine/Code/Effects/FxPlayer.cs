using System;

namespace EvolutionEngine;

/// <summary>Where the parts of an effect are attached.</summary>
/// <param name="Root">Moves the effect, unless a part names a bone.</param>
/// <param name="Bone">Where a bone is in the world, or null when there is none. Called every frame.</param>
/// <param name="Body">The models of a character, for effects that cover it.</param>
internal sealed record FxAnchor( GameObject Root, Func<string, Transform?> Bone = null, IReadOnlyList<SkinnedModelRenderer> Body = null );

/// <summary>Plays an effect with everything it creates. It is only for the player at this computer, so each computer plays its own.</summary>
public sealed class FxPlayer : Component
{
	/// <summary>How many effects can play at places in the world. The oldest makes room for a new one.</summary>
	const int MostInWorld = 40;
	/// <summary>Effects can create each other.</summary>
	const int DeepestChild = 6;
	/// <summary>From how far hits can be seen, in inches.</summary>
	const float HitReach = 6000;
	/// <summary>In seconds. A part has nothing to show yet in the frame that it is made.</summary>
	const float ShortestLife = 0.06f;
	/// <summary>How long an effect in the world lasts when it doesn't end by itself.</summary>
	const float WorldLife = 10;
	/// <summary>How long what is there can take to end.</summary>
	const float LongestEnd = 15;
	/// <summary>How much speed is left when a pushed part bounces.</summary>
	const float Bounce = 0.35f;
	const float RestSpeed = 20;

	static readonly List<FxPlayer> InWorld = [];

	/// <summary>For effects that follow a speed or a throttle, from 0 to 1.</summary>
	public float Intensity { get; set; } = 1;
	/// <summary>Whether nothing of it is left.</summary>
	public bool IsDone => !IsValid || (_parts.Count == 0 && _waiting.Count == 0 && _repeating.Count == 0);

	/// <summary>Where something is, relative to something else.</summary>
	sealed class Place
	{
		/// <summary>Null for what the effect is attached to.</summary>
		public Place Parent;
		public string Bone;
		public bool AtCamera, WorldAxes, Upright;
		public Vector3 Position;
		public Rotation Rotation = Rotation.Identity;
		/// <summary>Set when it stays where it is in the world.</summary>
		public Transform? Fixed;
	}

	sealed class Part
	{
		/// <summary>Null when it only has other parts.</summary>
		public FxElement Element;
		public Place Place;
		public Part Owner;
		public bool EndsWithOwner, IsFinished, IsGone, IsFlying;
		public float Start, End;
		public Vector3 Velocity, Spin;
	}

	/// <summary>An effect that creates others, once or again and again.</summary>
	sealed class Source
	{
		public FxCreation Creation;
		public Place Place;
		public Part Owner;
		public float Scale, Next;
		public int Depth;
		/// <summary>What it made of each child. Null when nothing of it lasts, or there is only one round.</summary>
		public Part[] Made;
	}

	readonly record struct Order( float Time, Source From, int Child );

	readonly List<Part> _parts = [];
	readonly List<Order> _waiting = [];
	readonly List<Source> _repeating = [];
	readonly List<SoundHandle> _loops = [];
	readonly Place _root = new();
	FxContext _context;
	FxAnchor _anchor;
	Transform _origin;
	float _time;
	bool _finished, _playsSounds;

	static WarframeMount Mount => Sandbox.Mounting.Directory.Get( "warframe" ) as WarframeMount;

	/// <summary>Plays an effect at a place in the world. Returns null when there is nothing to show, and on a dedicated server.</summary>
	/// <param name="place">What points along z in the game points forward. The ballistic muzzle flashes go backward, so weapons attach them turned around.</param>
	/// <param name="target">Where beams end.</param>
	/// <param name="playSounds">Whether to play the sounds of the effect too. Often the caller already does.</param>
	internal static FxPlayer Play( Scene scene, string path, Transform place, Vector3? target = null, Vector3 velocity = default, float scale = 1, bool playSounds = false )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || Mount is not { Effects: { } library } mount || library.Find( path ) is not { } effect ) return null;
		return Play( scene, new FxContext( mount, library ) { Scale = scale, Velocity = velocity, Target = target }, effect, place, playSounds );
	}

	static FxPlayer Play( Scene scene, FxContext context, FxData effect, Transform place, bool playSounds )
	{
		if ( InWorld.Count >= MostInWorld ) InWorld[0].Remove();
		var player = Create( scene, context, place, playSounds );
		InWorld.Add( player );
		player._root.Fixed = place.WithScale( 1 );
		return player.Begin( effect );
	}

	/// <summary>
	/// Plays an effect that moves along. Returns null when there is nothing to show, and on a dedicated server.
	/// It is gone at once when the root is disabled.
	/// </summary>
	/// <param name="bone">Where the whole effect is. Null for the root.</param>
	/// <param name="offset">From the bone or the root.</param>
	/// <param name="playSounds">Whether to play the sounds of the effect too. Often the caller already does.</param>
	internal static FxPlayer Attach( FxAnchor anchor, string path, string bone = null, Transform? offset = null, Vector3? target = null, float scale = 1, bool firstPerson = false, bool playSounds = false )
	{
		if ( Application.IsDedicatedServer || anchor?.Root is not { IsValid: true, Active: true } root || Mount is not { Effects: { } library } mount || library.Find( path ) is not { } effect ) return null;
		var velocity = root.GetComponentInParent<Rigidbody>()?.Velocity ?? default;
		var player = Create( root.Scene, new FxContext( mount, library ) { Scale = scale, Velocity = velocity, Target = target, Body = anchor.Body, IsFirstPerson = firstPerson }, root.WorldTransform, playSounds );
		player._anchor = anchor;
		player._root.Bone = bone;
		if ( offset is { } from ) (player._root.Position, player._root.Rotation) = (from.Position, from.Rotation);
		return player.Begin( effect );
	}

	/// <summary>Plays what a hit effect has for the material that was hit, facing away from the surface.</summary>
	internal static void Hit( Scene scene, string path, Vector3 position, Vector3 normal, Surface surface, GameObject target )
	{
		if ( Application.IsDedicatedServer || !scene.IsValid() || normal.IsNearZeroLength || Mount is not { Effects: { } library } mount || library.Hit( path ) is not { } hit ) return;
		float reach = hit.Reach > 0 ? MathF.Min( hit.Reach, HitReach ) : HitReach;
		if ( scene.Camera is { } camera && camera.WorldPosition.Distance( position ) > reach || !hit.TryUse() ) return;

		var body = NpcBodyData.MaterialOf( target );
		var material = body ?? SurfaceSounds.MaterialOf( surface );
		// Characters don't always have a surface.
		if ( material is null && target.IsValid() && (target.GetComponentInParent<Sandbox.Npcs.BaseNpc>() is not null || target.GetComponentInParent<PlayerController>() is not null) ) material = "FLESH";

		var context = new FxContext( mount, library );
		var place = new Transform( position, Rotation.LookAt( normal ) );
		if ( hit.For( material, out var always ) is { } effect ) Play( scene, context, effect, place, false );
		if ( always is not null ) Play( scene, context, always, place, false );
		// A little out of the surface, so that the decal reaches it wherever it starts. On an enemy it would not follow the limb.
		if ( body is null && hit.MarkFor( material ) is { } mark ) FxDecal.Leave( scene, context, mark.Projector, new Transform( position + normal, Rotation.LookAt( -normal ) ), target, mark.Life, mark.MaxCount );
	}

	/// <summary>Moves the end of its beams.</summary>
	internal void PointAt( Vector3 target )
	{
		_context = _context with { Target = target };
		foreach ( var part in _parts )
			if ( part.Element is FxBeam beam && beam.IsValid() ) beam.PointAt( target );
	}

	/// <summary>Makes nothing new. What is there ends in its own time, also when the root is gone.</summary>
	public void Finish()
	{
		if ( _finished ) return;
		_finished = true;
		_waiting.Clear();
		_repeating.Clear();
		StopLoops();
		foreach ( var part in _parts ) Finish( part );
	}

	void Finish( Part part )
	{
		if ( part.IsFinished ) return;
		part.IsFinished = true;
		part.End = _time + LongestEnd;
		if ( part.Element.IsValid() ) part.Element.Finish();
	}

	static FxPlayer Create( Scene scene, FxContext context, Transform origin, bool playSounds )
	{
		using var push = scene.Push();
		var player = new GameObject( true, "effect" ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden }.AddComponent<FxPlayer>();
		(player._context, player._origin, player._playsSounds) = (context, origin.WithScale( 1 ), playSounds);
		return player;
	}

	FxPlayer Begin( FxData effect )
	{
		Create( effect, _root, null, null, _context.Scale, 0 );
		if ( !IsDone ) return this;
		Remove();
		return null;
	}

	/// <summary>Makes a part and what it creates.</summary>
	/// <param name="child">How something else creates it. Null for the effect that is played.</param>
	/// <param name="bursts">Whether what is pushed flies in any direction.</param>
	/// <returns>Null when it has nothing that lasts.</returns>
	Part Create( FxData effect, Place place, Part owner, FxChild child, float scale, int depth, bool bursts = false )
	{
		if ( effect.Kind is FxKind.Unknown or FxKind.Hit || depth > DeepestChild ) return null;
		var part = new Part { Place = place, Owner = owner, EndsWithOwner = child?.EndsWithOwner == true && owner is not null, Start = _time, End = float.PositiveInfinity };
		if ( child?.Ends == true ) part.End = _time + Game.Random.Float( child.Life.Min, child.Life.Max );
		// Nobody ends what is loose in the world.
		else if ( _anchor is null && !part.EndsWithOwner ) part.End = _time + MathF.Min( child?.Life.Max ?? WorldLife, WorldLife );
		if ( effect.Kind == FxKind.Decoration && place.Fixed is not null && child?.Push.Max > 0 ) Throw( part, child, bursts );

		var context = scale == _context.Scale ? _context : _context with { Scale = scale };
		if ( effect.Kind == FxKind.Decal && place.Fixed is { } spot )
		{
			FxDecal.Leave( Scene, context, effect, spot, life: child?.Ends == true ? part.End - _time : float.PositiveInfinity );
			return null;
		}
		// The caller shows the projectile itself, because it is what hits things. This has its trail and its lights.
		if ( effect.Kind is not (FxKind.Spawner or FxKind.Projectile) )
		{
			var host = new GameObject( GameObject, true, effect.Name ) { NetworkMode = NetworkMode.Never, Flags = GameObjectFlags.NotSaved | GameObjectFlags.Hidden, WorldTransform = WorldOf( place ) };
			part.Element = FxElement.Create( host, context, effect );
			if ( part.Element is null ) host.Destroy();
			else part.Element.Intensity = Intensity;
		}
		// Something invisible can carry others, like the smoke of what flies out of an explosion.
		bool lasts = part.Element is not null || part.IsFlying;
		if ( lasts ) _parts.Add( part );

		var creation = _context.Library.CreationOf( effect );
		if ( creation.Sound is not null ) PlaySound( creation.Sound, place );
		if ( creation.Children.Length > 0 )
		{
			var source = new Source { Creation = creation, Place = place, Owner = lasts ? part : owner, Scale = scale, Depth = depth };
			if ( creation.Interval is { } interval )
			{
				source.Made = new Part[creation.Children.Length];
				source.Next = _time + Game.Random.Float( interval.Min, interval.Max );
				_repeating.Add( source );
			}
			CreateChildren( source );
		}
		if ( creation.SurfaceHit is not null ) HitGround( creation, WorldOf( place ).Position );
		return lasts ? part : null;
	}

	void CreateChildren( Source from )
	{
		var children = from.Creation.Children;
		for ( int i = 0; i < children.Length; i++ )
		{
			// What still lasts is not made again.
			if ( from.Made?[i] is { IsGone: false } ) continue;
			if ( children[i].Chance < 1 && Game.Random.Float( 1 ) >= children[i].Chance ) continue;
			float delay = Game.Random.Float( children[i].Delay.Min, children[i].Delay.Max );
			if ( delay > 0 ) _waiting.Add( new( _time + delay, from, i ) );
			else CreateChild( from, i );
		}
	}

	void CreateChild( Source source, int index )
	{
		var child = source.Creation.Children[index];
		var from = source.Place;
		float scale = source.Scale;
		var place = new Place { Parent = from, Bone = child.Bone, WorldAxes = child.WorldAxes, Position = child.Position * scale, Rotation = child.Rotation, Upright = child.Upright };
		if ( child.Attach == FxAttach.Root ) place.Parent = null;
		else if ( child.Attach == FxAttach.Camera ) place.AtCamera = true;
		if ( child.OnlyBone && child.Bone is null )
		{
			var holder = from;
			while ( holder is { Bone: null, Parent: not null } ) holder = holder.Parent;
			(place.Parent, place.Bone) = (holder.Bone is null ? from : holder.Parent, holder.Bone);
		}
		if ( child.PositionDeviation != default ) place.Position += new Vector3( Any( child.PositionDeviation ), Any( child.PositionDeviation ), Any( child.PositionDeviation ) ) * scale;
		if ( child.AnyRotation ) place.Rotation = Rotation.Random;
		else if ( child.RotationDeviation != default )
		{
			var axes = source.Creation.DeviationAxes;
			place.Rotation *= Rotation.FromAxis( Vector3.Up, Any( child.RotationDeviation ) * axes.z ) * Rotation.FromAxis( Vector3.Right, Any( child.RotationDeviation ) * axes.y ) * Rotation.FromAxis( Vector3.Forward, Any( child.RotationDeviation ) * axes.x );
		}
		if ( child.Attach == FxAttach.None ) place.Fixed = WorldOf( place );
		if ( child.Sound is not null ) PlaySound( child.Sound, place );
		if ( child.Effect is null ) return;
		var part = Create( child.Effect, place, source.Owner, child, scale * child.Scale, source.Depth + 1, source.Creation.Bursts );
		if ( source.Made is not null ) source.Made[index] = part;

		static float Any( (float Min, float Max) range ) => Game.Random.Float( range.Min, range.Max );
	}

	Transform WorldOf( Place place )
	{
		if ( place.Fixed is { } spot ) return spot;
		Transform from;
		if ( place.AtCamera && Scene.Camera is { } camera ) from = camera.WorldTransform;
		else if ( place.Bone is not null && _anchor?.Bone?.Invoke( place.Bone ) is { } bone ) from = bone;
		else from = place.Parent is not null ? WorldOf( place.Parent ) : _origin;
		var rotation = place.WorldAxes ? Rotation.Identity : from.Rotation;
		return new( from.Position + rotation * place.Position, place.Upright ? Rotation.Identity : rotation * place.Rotation );
	}

	protected override void OnUpdate()
	{
		if ( !Active || _context is null ) return;
		if ( _anchor?.Root is { IsValid: true, Active: false } )
		{
			Remove();
			return;
		}
		if ( _anchor is not null && !_anchor.Root.IsValid() ) Finish();
		_time += Time.Delta;

		for ( int i = 0; i < _waiting.Count; i++ )
		{
			var order = _waiting[i];
			if ( order.Time > _time ) continue;
			_waiting.RemoveAt( i-- );
			CreateChild( order.From, order.Child );
		}
		for ( int i = 0; i < _repeating.Count; i++ )
		{
			var source = _repeating[i];
			if ( source.Owner is { IsGone: true } ) _repeating.RemoveAt( i-- );
			else if ( _time >= source.Next )
			{
				var interval = source.Creation.Interval.Value;
				source.Next = _time + MathF.Max( Game.Random.Float( interval.Min, interval.Max ), ShortestLife );
				CreateChildren( source );
			}
		}
		for ( int i = 0; i < _parts.Count; i++ )
			if ( !Update( _parts[i] ) ) _parts.RemoveAt( i-- );

		if ( IsDone ) Remove();
		else Move();
	}

	/// <returns>Whether something of it is left.</returns>
	bool Update( Part part )
	{
		if ( part.IsFlying ) Fly( part );
		bool isOld = _time - part.Start > ShortestLife;
		bool isOver = part.Element.IsValid() ? part.Element.IsDone && isOld : part.Element is not null || part.IsFinished;
		// This also ends what takes too long to finish.
		if ( _time >= part.End )
		{
			isOver |= part.IsFinished;
			Finish( part );
		}
		if ( isOld && part.EndsWithOwner && part.Owner.IsGone ) Finish( part );
		if ( !isOver )
		{
			if ( part.Element.IsValid() ) part.Element.Intensity = Intensity;
			return true;
		}
		part.IsGone = true;
		if ( part.Element.IsValid() ) part.Element.GameObject.Destroy();
		return false;
	}

	/// <summary>Once more after everything has moved, so that nothing lags behind.</summary>
	protected override void OnPreRender()
	{
		if ( Active && _context is not null ) Move();
	}

	void Move()
	{
		if ( _anchor is not null )
		{
			if ( !_anchor.Root.IsValid() ) return;
			_origin = _anchor.Root.WorldTransform.WithScale( 1 );
		}
		foreach ( var part in _parts )
			if ( part.Element.IsValid() && (part.IsFlying || part.Place.Fixed is null) ) part.Element.WorldTransform = WorldOf( part.Place );
		foreach ( var loop in _loops ) loop.Position = WorldOf( _root ).Position;
	}

	/// <summary>The game says how hard it pushes, but not where to. What bursts flies away from the ground, and what is dropped falls.</summary>
	void Throw( Part part, FxChild child, bool bursts )
	{
		part.IsFlying = true;
		part.Velocity = _context.Velocity;
		if ( bursts )
		{
			var rotation = part.Place.Fixed.Value.Rotation;
			var direction = Vector3.Random.Normal;
			if ( direction.Dot( rotation.Up + rotation.Forward ) < 0 ) direction = -direction;
			part.Velocity = direction * Game.Random.Float( child.Push.Min, child.Push.Max );
		}
		part.Spin = Vector3.Random.Normal * Game.Random.Float( child.Spin.Min, child.Spin.Max ).RadianToDegree();
	}

	void Fly( Part part )
	{
		var place = part.Place.Fixed.Value;
		part.Velocity += Scene.PhysicsWorld.Gravity * Time.Delta;
		var end = place.Position + part.Velocity * Time.Delta;
		var trace = Scene.Trace.Ray( place.Position, end ).WithoutTags( "trigger", "player" );
		if ( _anchor?.Root.IsValid() == true ) trace = trace.IgnoreGameObjectHierarchy( _anchor.Root.Root );
		var result = trace.Run();
		if ( result.Hit )
		{
			end = result.HitPosition + result.Normal * 0.5f;
			part.Velocity = Vector3.Reflect( part.Velocity, result.Normal ) * Bounce;
			part.Spin *= Bounce;
			if ( part.Velocity.Length < RestSpeed ) part.Velocity = part.Spin = default;
		}
		var turn = part.Spin.IsNearZeroLength ? Rotation.Identity : Rotation.FromAxis( part.Spin.Normal, part.Spin.Length * Time.Delta );
		part.Place.Fixed = new( end, turn * place.Rotation );
	}

	void HitGround( FxCreation creation, Vector3 position )
	{
		var ground = Scene.Trace.Ray( position + Vector3.Up, position + Vector3.Down * creation.SurfaceReach ).WithoutTags( "trigger", "player" ).IgnoreDynamic().Run();
		if ( ground.Hit && !ground.StartedSolid ) Hit( Scene, creation.SurfaceHit, ground.HitPosition, ground.Normal, ground.Surface, ground.GameObject );
	}

	void PlaySound( string path, Place place )
	{
		if ( !_playsSounds || _context.Mount.Sounds?.Find( path ) is not { } sound ) return;
		var handle = Sound.Play( sound.Event, WorldOf( place ).Position );
		if ( sound.Loops && handle.IsValid() ) _loops.Add( handle );
	}

	void StopLoops()
	{
		foreach ( var loop in _loops ) loop.Stop( ShortestLife );
		_loops.Clear();
	}

	void Remove()
	{
		InWorld.Remove( this );
		_parts.Clear();
		_waiting.Clear();
		_repeating.Clear();
		if ( GameObject.IsValid() ) GameObject.Destroy();
	}

	protected override void OnDestroy()
	{
		InWorld.Remove( this );
		StopLoops();
	}
}
