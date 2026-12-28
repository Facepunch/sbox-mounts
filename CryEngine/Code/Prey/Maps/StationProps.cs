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
/// What has been moved stays where it was left, and isn't in the way while nobody is in its area.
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
		public Transform World;
		public string Name;
		public SceneObject Stand;
		public GameObject Real;
		public Rigidbody Body;
		public bool Gone, Floats;

		/// <summary>It's hardened gloo, which stays where it is until it's smashed.</summary>
		public bool Breaks, Broken;
	}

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

	public void Add( Model model, Transform world, string name, bool breaks = false )
	{
		// Some are there twice, and would throw each other about
		if ( !known.Add( (model, (int)MathF.Round( world.Position.x ), (int)MathF.Round( world.Position.y ), (int)MathF.Round( world.Position.z )) ) )
			return;
		items.Add( new Item { Model = model, World = world, Name = name, Breaks = breaks } );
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
		item.Stand ??= new SceneObject( area.Scene.SceneWorld, item.Model, item.World ) { Flags = { CastShadows = true } };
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
			else if ( !area.Has( item.Real.WorldPosition ) )
			{
				// Somebody has taken it along to where they are now
				item.Real.Tags.Remove( Tag );
				(item.Real, item.Body, item.Gone) = (null, null, true);
			}
			else
				item.Real.Enabled = false;
		}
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
			(item.Real, item.Body, item.Gone) = (null, null, false);
			if ( item.Broken )
				area.AskAgain( item.Model.Bounds.Transform( item.World ) );
			item.Broken = false;
			Stand( item, shown );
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
			foreach ( var item in items.Where( x => !x.Gone && (x.Real is null || x.Real.IsValid() && !x.Real.Enabled) ).Select( x => (Item: x, Apart: (x.Real?.WorldPosition ?? x.World.Position).Distance( eye )) ).Where( x => x.Apart < reach ).OrderBy( x => x.Item.Breaks && x.Apart < InTheWay ? 0 : 1 ).ThenBy( x => x.Apart ) )
				next.Enqueue( item.Item );
			foreach ( var item in items )
			{
				if ( item.Real is null )
					continue;
				if ( !item.Real.IsValid() )
					item.Gone = true;
				else if ( item.Body.IsValid() && !item.Body.Sleeping )
				{
					Weigh( item );
					if ( IsLost( item ) )
						PutBack( item );
				}
			}
		}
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
		var made = new GameObject( false, item.Name ) { WorldTransform = item.World };
		made.Flags |= GameObjectFlags.NotSaved;
		made.NetworkMode = NetworkMode.Never;
		made.Tags.Add( Tag );
		// The tool that removes things only does so to those that have this
		made.Tags.Add( "removable" );
		if ( item.Breaks )
		{
			made.AddComponent<ModelRenderer>().Model = item.Model;
			var shape = made.AddComponent<ModelCollider>();
			(shape.Model, shape.Static) = (item.Model, true);
			made.AddComponent<StationGloo>();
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
		}
		item.Stand?.Delete();
		item.Stand = null;
	}

	/// <summary>Has the gloo at a place come apart, if there's any that hasn't yet.</summary>
	public bool Smash( Vector3 at, Vector3 along, Model[] shards )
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
		if ( shown )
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

	public void Clear()
	{
		foreach ( var item in items )
		{
			item.Stand?.Delete();
			if ( item.Real.IsValid() )
				item.Real.Destroy();
		}
		items.Clear();
		next.Clear();
		changed.Clear();
		known.Clear();
		shown = false;
	}
}
