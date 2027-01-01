using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;

namespace Prey.Maps;

/// <summary>
/// Everybody's machine has the station's loose things for itself. Whoever has one move tells all others where it goes until it lies still,
/// and theirs go along with that. Each remembers where they've been left, and the host tells whoever joins later.
/// </summary>
[Hide]
public sealed class StationShare : Component
{
	/// <summary>It's been hit or is held by who tells of it, it lies still now, it's gone altogether, it hangs where it's been left.</summary>
	internal const byte Struck = 1, Rests = 2, Gone = 4, Fixed = 8;

	/// <summary>How many are told of at once, for it to fit into what's sent as a whole.</summary>
	internal const int Together = 20;

	/// <summary>Where they've been left, by their areas and what they are in there.</summary>
	static readonly Dictionary<(ulong Area, int Which), (Vector3 At, Rotation Turned, byte How)> left = new();
	static WeakReference<Scene> of;

	static void Know( Scene scene )
	{
		if ( of is not null && of.TryGetTarget( out var known ) && known == scene )
			return;
		left.Clear();
		of = new( scene );
	}

	internal static void Forget() => left.Clear();

	internal static void Note( Scene scene, ulong area, int which, Vector3 at, Rotation turned, byte how )
	{
		Know( scene );
		left[(area, which)] = (at, turned, (how & Gone) != 0 ? Gone : (byte)(Rests | how & Fixed));
	}

	/// <summary>Has an area's things be where they've been left.</summary>
	internal static void Settle( Scene scene, ulong area, StationProps props )
	{
		Know( scene );
		foreach ( var (its, how) in left )
		{
			if ( its.Area == area )
				props.Hear( its.Which, how.At, how.Turned, default, how.How, Guid.Empty, 0 );
		}
	}

	/// <summary>Those that are on their way, and which of them get lost on the way doesn't matter.</summary>
	[Rpc.Broadcast( NetFlags.Unreliable )]
	internal static void Tell( ulong area, float time, int[] which, Vector3[] at, Rotation[] turned, Vector3[] speed, byte[] how ) => Hear( area, time, which, at, turned, speed, how );

	/// <summary>Those that have come to lie still, or are gone.</summary>
	[Rpc.Broadcast]
	internal static void Leave( ulong area, float time, int[] which, Vector3[] at, Rotation[] turned, Vector3[] speed, byte[] how ) => Hear( area, time, which, at, turned, speed, how );

	static void Hear( ulong area, float time, int[] which, Vector3[] at, Rotation[] turned, Vector3[] speed, byte[] how )
	{
		if ( which is null || at?.Length != which.Length || turned?.Length != which.Length || speed?.Length != which.Length || how?.Length != which.Length )
			return;
		var scene = Game.ActiveScene;
		bool mine = Rpc.CallerId == Connection.Local?.Id;
		var props = mine ? null : StationWorld.PropsOf( scene, area );
		for ( int i = 0; i < which.Length; i++ )
		{
			// Only what's taken for true is remembered
			if ( mine || props is null || props.Hear( which[i], at[i], turned[i], speed[i], how[i], Rpc.CallerId, time ) )
				Note( scene, area, which[i], at[i], turned[i], how[i] );
		}
	}

	/// <summary>Everything that has been moved in an area is back where it was at first.</summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	internal static void Restore( ulong area )
	{
		foreach ( var its in left.Keys.Where( x => x.Area == area ).ToArray() )
			left.Remove( its );
		if ( Rpc.CallerId != Connection.Local?.Id )
			StationWorld.PropsOf( Game.ActiveScene, area )?.PutAllBack();
	}

	/// <summary>Tells whoever asks for it where everything has been left. Host only.</summary>
	internal static void Answer( Scene scene, Connection who )
	{
		Know( scene );
		using ( Rpc.FilterInclude( who ) )
		{
			foreach ( var area in left.GroupBy( x => x.Key.Area ) )
			{
				foreach ( var some in area.Chunk( 200 ) )
					TellLeft( area.Key, some.Select( x => x.Key.Which ).ToArray(), some.Select( x => x.Value.At ).ToArray(), some.Select( x => x.Value.Turned ).ToArray(), some.Select( x => x.Value.How ).ToArray() );
			}
		}
	}

	[Rpc.Broadcast( NetFlags.HostOnly )]
	static void TellLeft( ulong area, int[] which, Vector3[] at, Rotation[] turned, byte[] how )
	{
		if ( Networking.IsHost )
			return;
		var scene = Game.ActiveScene;
		var props = StationWorld.PropsOf( scene, area );
		for ( int i = 0; i < which.Length; i++ )
		{
			Note( scene, area, which[i], at[i], turned[i], how[i] );
			props?.Hear( which[i], at[i], turned[i], default, how[i], Guid.Empty, 0 );
		}
	}

	// ---- What somebody has taken along to another area

	/// <summary>What it's a model of, for one that everybody can load.</summary>
	string model;
	TimeSince still;

	/// <summary>It's nobody's but this player's until they've put it down. Then it's there for everybody, as anything else that's been spawned.</summary>
	internal static void Take( GameObject thing, Model its )
	{
		if ( its?.Name is { } name && name.StartsWith( Known ) )
			thing.AddComponent<StationShare>().model = name;
	}

	const string Known = "mount://" + PreyGameMount.Id + "/props/";

	protected override void OnUpdate()
	{
		if ( model is null || GetComponent<Rigidbody>() is not { } body || !body.Sleeping )
			still = 0;
		else if ( still > 1 )
		{
			PutDown( model, WorldTransform );
			DestroyGameObject();
		}
	}

	[Rpc.Host]
	static void PutDown( string name, Transform at )
	{
		if ( name?.StartsWith( Known ) != true || Model.Load( name ) is not { IsError: false } model )
			return;
		var go = Game.ActiveScene.CreateObject( false );
		go.Name = "Prop";
		go.WorldTransform = at;
		go.Tags.Add( "removable" );
		var prop = go.AddComponent<Prop>();
		prop.StartAsleep = true;
		prop.Model = model;
		go.Enabled = true;
		go.NetworkSpawn();
	}
}
