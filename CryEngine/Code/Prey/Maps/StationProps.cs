using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Sandbox.Mounting;

namespace Prey.Maps;

/// <summary>One of the game's props for the spawn menu.</summary>
internal sealed class PropModel( PropKind kind ) : ResourceLoader<PreyGameMount>
{
	protected override async Task<object> LoadAsync()
	{
		var station = Host.Station;
		var key = new ModelKey( kind.Model, null );
		if ( station.GetLoose( key ) is { } known )
			return known;
		if ( ThreadSafe.IsMainThread )
			station.Prepare( key, null );
		else
		{
			await GameTask.RunInThreadAsync( () =>
			{
				station.Prepare( key, null );
				return true;
			} );
			await GameTask.MainThread();
		}
		return station.GetLoose( key );
	}

	public static void Register( PreyGameMount host, MountContext context )
	{
		foreach ( var kind in PropKind.All.Where( x => host.Files.Exists( x.Model ) ) )
			context.Add( ResourceType.Model, kind.Path, new PropModel( kind ) );
	}
}

/// <summary>
/// What's loose in an area. All of it is drawn, but only what's near to somebody is a prop with physics, which lies still until it's touched.
/// What has been moved stays where it was left, and isn't in the way while nobody is in its area. Everybody sees it there (<see cref="StationShare"/>).
/// </summary>
internal sealed class StationProps( StationWorld area )
{
	/// <summary>Those that belong to an area have this, and don't count as somebody's who has been left there.</summary>
	public const string Tag = "prey_prop";

	const float Within = 2200, LookEvery = 0.2f;

	// A frame in which any come to be takes the engine some twenty milliseconds more, be it one or thirty. The fewer of those the better
	const double FrameTime = 6;

	// Gloo that's no further than this is made before anything that's only there to be knocked over
	const float InTheWay = 1200;

	sealed class Item
	{
		public Model Model;
		/// <summary>Which of the area's things it is, on every machine.</summary>
		public int Which;

		/// <summary>Where it was at first, and where it is or has last been left, as far as others know.</summary>
		public Transform World, At;
		public string Name;
		public SceneObject Stand;
		public GameObject Real;
		public Rigidbody Body;
		public bool Gone, Floats;

		/// <summary>It's hardened gloo, which stays where it is until it's smashed.</summary>
		public bool Breaks, Broken;

		/// <summary>Others go by where it is here, and it's been hit by who plays here.</summary>
		public bool Mine;
		public RealTimeSince Struck = 1000;

		/// <summary>How long it has been on the move without anybody telling of that, and how long it has all but lain still.</summary>
		public RealTimeSince Loose, Still;

		/// <summary>Whose it is if it's somebody else's, where it goes there, and who last said that, and when.</summary>
		public Guid Theirs, By;
		public Vector3 Speed;
		public RealTimeSince Heard;
		public float Told;
		public bool Led => Theirs != Guid.Empty;

		/// <summary>It hangs where a physics gun has left it, as far as others know.</summary>
		public bool Fixed;
		public bool IsFixed => Body.IsValid() && !Body.MotionEnabled;
	}

	readonly Dictionary<int, Item> byWhich = new();
	readonly List<Item> led = new();

	readonly List<Item> items = new();
	readonly Queue<Item> next = new();

	/// <summary>Where gloo has come to be in the way that those who find their way about don't know of yet.</summary>
	readonly List<BBox> changed = new();

	/// <summary>Whether there's gloo close by that will be in the way in a moment.</summary>
	public bool Settling => changed.Count > 0 || next.Any( x => x.Breaks && x.World.Position.Distance( last ) < InTheWay );
	Vector3 last;
	readonly HashSet<(Model, int, int, int)> known = new();
	TimeSince sinceLooked;
	bool shown;

	public int Count => items.Count;
	public int Real => items.Count( x => x.Real.IsValid() && x.Real.Enabled );
	public int Moved => items.Count( x => x.Real.IsValid() && HasMoved( x ) );
	public int Returned { get; private set; }
	public IEnumerable<GameObject> Objects => items.Where( x => x.Real.IsValid() ).Select( x => x.Real );

	public int Breakable => items.Count( x => x.Breaks );
	public int Broken => items.Count( x => x.Broken );

	public void Add( Model model, Transform world, string name, int which, bool breaks = false )
	{
		// Some are there twice, and would throw each other about
		if ( !known.Add( (model, (int)MathF.Round( world.Position.x ), (int)MathF.Round( world.Position.y ), (int)MathF.Round( world.Position.z )) ) )
			return;
		var item = new Item { Model = model, Which = which, World = world, At = world, Name = name, Breaks = breaks };
		items.Add( item );
		if ( !breaks )
			byWhich[which] = item;
	}

	/// <summary>Has all of them drawn, with a tag for as long as they aren't to be seen.</summary>
	public void Ready( string tag )
	{
		foreach ( var item in items )
			Stand( item, true ).Tags.Add( tag );
	}

	public void IsReady( string tag )
	{
		foreach ( var item in items )
			item.Stand?.Tags.Remove( tag );
	}

	SceneObject Stand( Item item, bool on )
	{
		item.Stand ??= new SceneObject( area.Scene.SceneWorld, item.Model, item.At ) { Flags = { CastShadows = true } };
		item.Stand.RenderingEnabled = on;
		return item.Stand;
	}

	static bool HasMoved( Item item ) => item.Body.IsValid() && !item.Body.Sleeping
		|| item.Real.WorldPosition.Distance( item.World.Position ) > 0.5f || item.Real.WorldRotation.Distance( item.World.Rotation ) > 1;

	/// <summary>Has them there for whoever has come into the area, or not any more once they've left it.</summary>
	public void Show( bool on )
	{
		shown = on;
		next.Clear();
		sinceLooked = 1;
		var others = led.ToHashSet();
		if ( !on )
		{
			// Whoever's still there goes on with them
			foreach ( var item in items.Where( x => x.Mine ) )
				Tell( item, StationShare.Rests );
			Send( true );
			foreach ( var item in others )
				LetGo( item );
		}
		if ( on )
			Restore();
		foreach ( var item in items )
		{
			if ( item.Gone )
				continue;
			if ( !item.Real.IsValid() )
			{
				if ( item.Real is not null )
					item.Gone = true;
				else
					Stand( item, on );
				continue;
			}
			// What has been moved comes back once there's something under it
			if ( on )
				continue;
			if ( !HasMoved( item ) )
			{
				item.Real.Destroy();
				(item.Real, item.Body) = (null, null);
				Stand( item, false );
			}
			else if ( !area.Has( item.Real.WorldPosition ) && !others.Contains( item ) )
			{
				// Somebody has taken it along to where they are now
				item.Real.Tags.Remove( Tag );
				StationShare.Take( item.Real, item.Model );
				Tell( item, StationShare.Gone );
				(item.Real, item.Body, item.Gone) = (null, null, true);
			}
			else
				item.Real.Enabled = false;
		}
		Send( true );
	}

	/// <summary>Cleaning up the map takes all that wasn't there when it had just loaded. They're where they were at first then.</summary>
	void Restore()
	{
		// What has been smashed is gone without anybody having cleaned up
		var made = items.Where( x => x.Real is not null && !x.Broken ).ToArray();
		if ( made.Length < 3 || made.Any( x => x.Real.IsValid() ) )
			return;
		foreach ( var item in items )
		{
			if ( item.Broken )
				area.AskAgain( item.Model.Bounds.Transform( item.World ) );
			item.Broken = false;
			PutBackFirst( item );
		}
		if ( Networking.IsHost )
			StationShare.Restore( area.AreaId );
	}

	void PutBackFirst( Item item )
	{
		(item.Real, item.Body, item.Gone, item.Mine, item.Fixed, item.Theirs, item.At) = (null, null, false, false, false, Guid.Empty, item.World);
		led.Remove( item );
		Stand( item, shown ).Transform = item.World;
	}

	/// <summary>The one who has the game going has cleaned up. Whatever has been moved here is where it was at first, too.</summary>
	public void PutAllBack()
	{
		foreach ( var item in items.Where( x => !x.Breaks && (x.Gone || x.At != x.World || x.Real.IsValid() && HasMoved( x )) ).ToArray() )
		{
			if ( item.Real.IsValid() )
				item.Real.Destroy();
			PutBackFirst( item );
		}
	}

	/// <summary>Every frame while somebody's in the area.</summary>
	/// <param name="solid">How far around it's all solid by now.</param>
	public void Update( Vector3 eye, float solid )
	{
		if ( !shown )
			return;
		last = eye;
		if ( sinceLooked > LookEvery )
		{
			sinceLooked = 0;
			Restore();
			next.Clear();
			float reach = MathF.Min( Within, solid );
			foreach ( var item in items.Where( x => !x.Gone && (x.Real is null || x.Real.IsValid() && !x.Real.Enabled) ).Select( x => (Item: x, Apart: (x.Real?.WorldPosition ?? x.At.Position).Distance( eye )) ).Where( x => x.Apart < reach ).OrderBy( x => x.Item.Breaks && x.Apart < InTheWay ? 0 : 1 ).ThenBy( x => x.Apart ) )
				next.Enqueue( item.Item );
			foreach ( var item in items )
			{
				if ( item.Real is null )
					continue;
				if ( !item.Real.IsValid() )
				{
					// Taken away or broken here, which it is for all others as well
					if ( !item.Gone && !item.Breaks )
						Tell( item, StationShare.Gone );
					item.Gone = true;
				}
				else if ( !item.Led && item.Body.IsValid() && !item.Body.Sleeping )
				{
					Weigh( item );
					if ( IsLost( item ) )
						PutBack( item );
				}
			}
		}
		Carry();
		Share();
		Follow();
		var clock = System.Diagnostics.Stopwatch.StartNew();
		while ( next.Count > 0 && clock.Elapsed.TotalMilliseconds < FrameTime )
			Make( next.Dequeue() );
		// All of it at once, as every part of the mesh takes a while to make
		if ( changed.Count > 0 && !(next.TryPeek( out var other ) && other.Breaks) )
		{
			foreach ( var around in changed )
				area.AskAgain( around );
			changed.Clear();
		}
	}

	void Make( Item item )
	{
		if ( item.Real.IsValid() )
		{
			item.Real.Enabled = true;
			return;
		}
		var made = new GameObject( false, item.Name ) { WorldTransform = item.At };
		made.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		made.NetworkMode = NetworkMode.Never;
		made.Tags.Add( Tag );
		// The tool that removes things only does so to those that have this
		made.Tags.Add( "removable" );
		if ( item.Breaks )
		{
			made.AddComponent<ModelRenderer>().Model = item.Model;
			var shape = made.AddComponent<ModelCollider>();
			(shape.Model, shape.Static) = (item.Model, true);
			made.AddComponent<StationGloo>().World = area;
			made.Enabled = true;
			item.Real = made;
			item.Stand?.Delete();
			item.Stand = null;
			changed.Add( item.Model.Bounds.Transform( item.World ) );
			return;
		}
		var prop = made.AddComponent<Prop>();
		prop.StartAsleep = true;
		prop.Model = item.Model;
		made.Enabled = true;
		(item.Real, item.Body, item.Floats) = (made, made.GetComponent<Rigidbody>(), false);
		if ( item.Body.IsValid() )
		{
			Weigh( item );
			item.Body.Sleeping = true;
			if ( item.Fixed )
				item.Body.MotionEnabled = false;
		}
		item.Stand?.Delete();
		item.Stand = null;
	}

	/// <summary>Has the gloo at a place come apart, if there's any that hasn't yet.</summary>
	public bool Smash( Vector3 at, Vector3 along, Model[] shards, bool before = false )
	{
		if ( items.Where( x => x.Breaks && !x.Gone ).MinBy( x => x.World.Position.Distance( at ) ) is not { } item || item.World.Position.Distance( at ) > 2 )
			return false;
		(item.Gone, item.Broken) = (true, true);
		item.Stand?.Delete();
		item.Stand = null;
		if ( item.Real.IsValid() )
			item.Real.Destroy();
		var around = item.Model.Bounds.Transform( item.World );
		area.AskAgain( around );
		if ( shown && !before )
			StationShard.Scatter( area.Scene, around.Center, around.Size.x / 2, along, shards );
		return true;
	}

	/// <summary>Whether it has fallen out of the station, where there's nothing for it to land on.</summary>
	static bool IsLost( Item item )
	{
		var at = item.Real.WorldPosition;
		return !item.Floats && at.z < item.World.Position.z - 200
			&& !item.Real.Scene.Trace.Ray( at, at + Vector3.Down * 6000 ).IgnoreDynamic().IgnoreGameObjectHierarchy( item.Real ).Run().Hit;
	}

	void PutBack( Item item )
	{
		item.Real.WorldTransform = item.World;
		item.Real.Transform.ClearInterpolation();
		item.Body.Velocity = 0;
		item.Body.AngularVelocity = 0;
		item.Body.Sleeping = true;
		Returned++;
		Tell( item, StationShare.Rests );
	}

	/// <summary>Nothing falls where the station has no gravity.</summary>
	static void Weigh( Item item )
	{
		bool floats = StationWorld.Floats( item.Real.Scene, item.Real.WorldPosition, out _, out _ );
		if ( floats == item.Floats )
			return;
		item.Floats = floats;
		item.Body.Gravity = !floats;
		item.Body.LinearDamping = floats ? 0.1f : 0;
		item.Body.AngularDamping = floats ? 0.1f : 0;
	}

	// ---- The same for everybody

	/// <summary>How often others are told, in seconds, and how long what somebody else has moving goes on without hearing of it.</summary>
	const float ShareEvery = 0.08f, Silence = 0.8f;

	/// <summary>How long one that's nearer to somebody else is left to them, in case it moves there as well.</summary>
	const float LeftToThem = 0.25f;

	RealTimeSince sinceShared;
	readonly List<(Item Item, byte How)> telling = new();

	void Tell( Item item, byte how )
	{
		item.Mine = false;
		if ( (how & StationShare.Rests) != 0 && (item.Fixed = item.IsFixed) )
			how |= StationShare.Fixed;
		if ( item.Real.IsValid() )
			item.At = item.Real.WorldTransform.WithScale( item.World.Scale );
		telling.Add( (item, how) );
	}

	/// <summary>Says what there is to say.</summary>
	/// <param name="sure">Whether it has to get there.</param>
	void Send( bool sure )
	{
		foreach ( var some in telling.Chunk( StationShare.Together ) )
		{
			var which = some.Select( x => x.Item.Which ).ToArray();
			var at = some.Select( x => area.Unmoved( x.Item.At.Position ) ).ToArray();
			var turned = some.Select( x => area.Unturned( x.Item.At.Rotation ) ).ToArray();
			var speed = some.Select( x => (x.How & (StationShare.Rests | StationShare.Gone)) == 0 && x.Item.Body.IsValid() ? area.UnmovedWay( x.Item.Body.Velocity ) : Vector3.Zero ).ToArray();
			var how = some.Select( x => x.How ).ToArray();
			if ( sure )
				StationShare.Leave( area.AreaId, RealTime.Now, which, at, turned, speed, how );
			else
				StationShare.Tell( area.AreaId, RealTime.Now, which, at, turned, speed, how );
		}
		telling.Clear();
	}

	static bool IsElsewhere( Item item )
	{
		var now = item.Real.WorldTransform;
		return now.Position.Distance( item.At.Position ) > 0.4f || now.Rotation.Distance( item.At.Rotation ) > 1.2f;
	}

	/// <summary>The physics gun this machine's player has out. It's the game mode's, which nothing is known of here but its name.</summary>
	BaseCombatWeapon Gun() => area.Scene.GetAllComponents<BaseCombatWeapon>().FirstOrDefault( x => !x.IsProxy && x.GetType().Name == "Physgun" && x.Holder is PlayerController { IsProxy: false } );

	/// <summary>Tells whether this machine's player has something in its beam, or is null if they don't have one out.</summary>
	Func<GameObject, bool> Holds()
	{
		var gun = Gun();
		if ( !gun.IsValid() || Game.TypeLibrary.GetType( gun.GetType() )?.Methods.FirstOrDefault( x => x.Name == "IsGrabbing" ) is not { } asks )
			return null;
		return thing => asks.InvokeWithReturn<bool>( gun, new object[] { thing } );
	}

	/// <summary>What's being carried, whether it's been let go of though the beam's still on it, and whether it takes harm from what it hits.</summary>
	(Item Item, bool Over, bool Harms) carried;

	/// <summary>
	/// The gun only carries what the host has agreed to, who can't know of what's just on this machine. So for whoever has joined
	/// it's carried from here, the way the gun does it.
	/// </summary>
	void Carry()
	{
		if ( Networking.IsHost )
			return;
		object held = null;
		var gun = Gun();
		if ( gun.IsValid() )
			held = Game.TypeLibrary.GetType( gun.GetType() )?.GetProperty( "_state" )?.GetValue( gun );
		var kind = held is null ? null : Game.TypeLibrary.GetType( held.GetType() );
		T Get<T>( string name ) => kind?.GetProperty( name )?.GetValue( held ) is T its ? its : default;
		var body = Get<bool>( "Active" ) ? Get<Rigidbody>( "Body" ) : null;
		var item = !body.IsValid() ? null : carried.Item?.Body == body ? carried.Item : items.FirstOrDefault( x => x.Body == body );
		if ( item != carried.Item )
		{
			if ( carried.Item?.Body is { } last && last.IsValid() )
				last.EnableImpactDamage = carried.Harms;
			carried = (item, false, item is not null && body.EnableImpactDamage);
			if ( item is not null )
			{
				LetGo( item );
				body.MotionEnabled = true;
				body.EnableImpactDamage = false;
			}
		}
		if ( item is null || carried.Over || gun.Holder is not PlayerController player )
			return;
		item.Struck = 0;
		var eye = player.EyeTransform;
		bool pulls = Get<bool>( "Pulling" );
		if ( pulls ? Input.Pressed( "attack1" ) : Input.Down( "attack2" ) )
		{
			carried.Over = true;
			if ( pulls )
				body.Velocity = eye.Rotation.Forward * Thrown;
			else
				(body.Velocity, body.AngularVelocity, body.MotionEnabled) = (0, 0, false);
			return;
		}
		body.Sleeping = false;
		var point = body.PhysicsBody.Transform.WithScale( body.WorldScale ).PointToWorld( Get<Vector3>( "LocalOffset" ) );
		var forward = eye.Rotation.Forward;
		float apart = pulls ? MathF.Max( 0, 50 + Vector3.Dot( point - body.FindClosestPoint( eye.Position ), forward ) ) : Get<float>( "GrabDistance" );
		var turned = (pulls ? eye.Rotation : Rotation.FromYaw( eye.Rotation.Yaw() )) * Get<Rotation>( "GrabOffset" );
		const float hurry = 14;
		body.Velocity = ((eye.Position + forward * apart - point) * hurry).ClampLength( 4000 );
		body.AngularVelocity = Spin( body.WorldRotation, turned ) * hurry;
	}

	/// <summary>How fast the gun throws what it has pulled in.</summary>
	const float Thrown = 2000;

	/// <summary>The turn from one way of lying to another, about its axis and by as much as it's long.</summary>
	static Vector3 Spin( Rotation from, Rotation to )
	{
		var turn = to * from.Inverse;
		if ( turn.w < 0 )
			turn = new Rotation( -turn.x, -turn.y, -turn.z, -turn.w );
		var axis = new Vector3( turn.x, turn.y, turn.z );
		return axis.Length < 0.001f ? 0 : axis.Normal * (2 * MathF.Atan2( axis.Length, turn.w ));
	}

	/// <summary>Finds what moves here, and tells others of it if that's up to this machine: it is for what its player has hit, and for what's nearest to them.</summary>
	void Share()
	{
		if ( sinceShared < ShareEvery )
			return;
		sinceShared = 0;
		// Some have been put back or are gone since
		Send( true );
		Vector3? me = null;
		var others = new List<Vector3>();
		foreach ( var player in area.Scene.GetAllComponents<PlayerController>() )
		{
			if ( player.IsProxy )
				others.Add( player.WorldPosition );
			else
				me = player.WorldPosition;
		}
		var holds = Holds();
		var rests = new List<Item>();
		foreach ( var item in items )
		{
			// What's in somebody's beam is theirs for as long as it's there
			if ( holds is not null && item.Real.IsValid() && item.Body.IsValid() && (item.Led || !item.Body.Sleeping) && !item.IsFixed && holds( item.Real ) )
			{
				item.Struck = 0;
				LetGo( item );
			}
			if ( item.Breaks || item.Gone || item.Led || !item.Real.IsValid() || !item.Real.Enabled || !item.Body.IsValid() )
				continue;
			if ( item.Body.Sleeping || item.IsFixed || !item.Mine && !IsElsewhere( item ) )
			{
				item.Loose = 0;
				if ( item.Mine || IsElsewhere( item ) || item.IsFixed != item.Fixed && (item.IsFixed || item.Body.Sleeping) )
					rests.Add( item );
				continue;
			}
			if ( !item.Mine )
			{
				var at = item.Real.WorldPosition;
				if ( item.Struck > 1 && item.Loose < LeftToThem && others.Count > 0 && (me is not { } mine || others.Any( x => x.DistanceSquared( at ) < mine.DistanceSquared( at ) )) )
					continue;
				(item.Mine, item.Still) = (true, 0);
			}
			// One that only trembles is as good as still
			if ( IsElsewhere( item ) )
				item.Still = 0;
			else if ( item.Still > 2 )
			{
				rests.Add( item );
				continue;
			}
			else if ( item.Still % 0.4f > ShareEvery )
				continue;
			item.At = item.Real.WorldTransform.WithScale( item.World.Scale );
			telling.Add( (item, item.Struck < 1 ? StationShare.Struck : (byte)0) );
		}
		Send( false );
		foreach ( var item in rests )
			Tell( item, StationShare.Rests );
		Send( true );
	}

	/// <summary>Whoever plays on this machine has hit one of them.</summary>
	public bool Strike( GameObject thing )
	{
		if ( items.FirstOrDefault( x => x.Real == thing ) is not { } item )
			return false;
		item.Struck = 0;
		if ( item.Led )
			LetGo( item );
		return true;
	}

	/// <summary>What somebody else says of one of them. False if they're wrong about that.</summary>
	/// <param name="who">Nobody if it's only where it has been left.</param>
	/// <param name="time">When that was for them.</param>
	public bool Hear( int which, Vector3 at, Rotation turned, Vector3 speed, byte how, Guid who, float time )
	{
		if ( !byWhich.TryGetValue( which, out var item ) || item.Gone )
			return true;
		var to = new Transform( area.Moved( at ), area.Turned( turned ), item.World.Scale );
		if ( who != Guid.Empty )
		{
			// What was sent before the last may come after it
			if ( item.By == who && time < item.Told )
				return false;
			// Both have it moving. It's whose it is that has hit it, or else that of one of them, which both see the same way
			bool mine = item.Struck < 1, theirs = (how & StationShare.Struck) != 0;
			if ( (item.Mine || mine) && (how & StationShare.Gone) == 0 && (mine != theirs ? mine : Connection.Local is { } me && me.Id.CompareTo( who ) < 0) )
				return false;
		}
		(item.Mine, item.At, item.By, item.Told, item.Fixed) = (false, to, who, time, (how & StationShare.Fixed) != 0);
		if ( (how & StationShare.Gone) != 0 )
		{
			LetGo( item );
			if ( item.Real.IsValid() )
				item.Real.Destroy();
			item.Stand?.Delete();
			(item.Real, item.Body, item.Stand, item.Gone) = (null, null, null, true);
			return true;
		}
		if ( !item.Real.IsValid() || !item.Real.Enabled || !item.Body.IsValid() )
		{
			if ( item.Real.IsValid() )
				item.Real.WorldTransform = to;
			else if ( item.Stand is not null )
				item.Stand.Transform = to;
			if ( item.Body.IsValid() )
				item.Body.MotionEnabled = !item.Fixed;
			return true;
		}
		if ( item.IsFixed && !item.Fixed )
			item.Body.MotionEnabled = true;
		if ( (how & StationShare.Rests) != 0 )
		{
			LetGo( item );
			item.Real.WorldTransform = to;
			item.Body.Velocity = 0;
			item.Body.AngularVelocity = 0;
			item.Body.Sleeping = true;
			if ( item.Fixed )
				item.Body.MotionEnabled = false;
			return true;
		}
		if ( !item.Led )
			led.Add( item );
		(item.Theirs, item.Speed, item.Heard) = (who, area.MovedWay( speed ), 0);
		return true;
	}

	/// <summary>It's nobody else's any more, and falls as it would.</summary>
	void LetGo( Item item )
	{
		if ( !item.Led )
			return;
		(item.Theirs, item.Loose) = (Guid.Empty, 0);
		led.Remove( item );
		if ( !item.Body.IsValid() )
			return;
		item.Floats = false;
		item.Body.Gravity = true;
		(item.Body.LinearDamping, item.Body.AngularDamping) = (0, 0);
		Weigh( item );
	}

	/// <summary>Those that somebody else has moving go where they do there. They're still in the way of all else.</summary>
	void Follow()
	{
		for ( int i = led.Count - 1; i >= 0; i-- )
		{
			var item = led[i];
			if ( !item.Real.IsValid() || !item.Body.IsValid() || item.Heard > Silence )
			{
				LetGo( item );
				continue;
			}
			var body = item.Body;
			var now = item.Real.WorldTransform;
			var to = item.At.Position + item.Speed * MathF.Min( item.Heard, 0.2f );
			body.Gravity = false;
			if ( body.Sleeping )
				body.Sleeping = false;
			if ( to.Distance( now.Position ) > 90 )
			{
				item.Real.WorldTransform = item.At;
				item.Real.Transform.ClearInterpolation();
				body.Velocity = item.Speed;
				continue;
			}
			const float hurry = 11;
			body.Velocity = item.Speed + (to - now.Position) * hurry;
			body.AngularVelocity = Spin( now.Rotation, item.At.Rotation ) * hurry;
		}
	}

	/// <summary>How many go along with somebody else's, and how many others go by here. For tests.</summary>
	public (int Theirs, int Mine) Sharing => (led.Count, items.Count( x => x.Mine ));

	public void Clear()
	{
		foreach ( var item in items )
		{
			item.Stand?.Delete();
			if ( item.Real.IsValid() )
				item.Real.Destroy();
		}
		items.Clear();
		byWhich.Clear();
		led.Clear();
		telling.Clear();
		next.Clear();
		changed.Clear();
		known.Clear();
		shown = false;
	}
}
