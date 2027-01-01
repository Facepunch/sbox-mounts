using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Sandbox;
using Prey.Effects;

namespace Prey;

/// <summary>
/// Shows the game's own effects on a creature, on something that flies about, or at a place. It's an object of its own, so that
/// what's in the air stays there for as long as it should when what it came from is gone. Every machine has its own.
/// </summary>
public sealed class EffectPlayer : Component
{
	/// <summary>Further away than this nothing new is shown of what's there all the time.</summary>
	const float Seen = 55 * Space.Metre, Bent = 22 * Space.Metre;

	sealed class Playing
	{
		public string Key;
		public EffectRun Run;
		public TimeUntil Ends;
		public bool Limited;
		public Func<bool> While;
	}

	sealed class Coming
	{
		public string Key, Effect;
		public Func<Transform?> Where;
		public TimeUntil Begins;
		public float Lasts, Size, Faint = 1;
		public bool Patient;
		public Func<bool> While;
	}

	readonly List<Playing> playing = new();
	readonly List<Coming> coming = new();
	readonly HashSet<string> worn = new();
	EffectDrawing drawing;

	// What it's on
	BaseCreature on;
	IReadOnlyDictionary<string, EffectPlaces.Place> places;
	Func<bool> there;
	bool gone, near = true, waits;

	/// <summary>A creature, as much of it as this needs to know.</summary>
	internal sealed record BaseCreature( Component Npc, SkinnedModelRenderer Renderer, Func<bool> Shown, Func<Vector3> Middle );

	/// <summary>Whether the game's effects can be shown here at all.</summary>
	internal static bool Works => !Application.IsDedicatedServer && PreyGameMount.Current is { Effects.Material: { } material } && material.IsValid();

	static EffectPlayer Make( Scene scene, Transform at, string name )
	{
		var go = scene.CreateObject( true );
		go.Name = name;
		go.Flags |= GameObjectFlags.NotSaved | GameObjectFlags.NotNetworked;
		go.WorldTransform = at.WithScale( 1 );
		return go.AddComponent<EffectPlayer>();
	}

	/// <summary>One for a creature, that knows its bones. Null where there's nothing to see.</summary>
	internal static EffectPlayer For( Component npc, CreatureKind kind, SkinnedModelRenderer renderer, Func<bool> shown, Func<Vector3> middle, IEnumerable<string> names )
	{
		if ( !Works )
			return null;
		var made = Make( npc.Scene, npc.WorldTransform, "Creature effects" );
		made.on = new BaseCreature( npc, renderer, shown, middle );
		made.there = () => npc.IsValid() && renderer.IsValid() && !npc.Tags.Has( "ragdoll" );
		made.waits = true;
		_ = made.Learn( kind, names.ToArray() );
		return made;
	}

	async Task Learn( CreatureKind kind, string[] names )
	{
		var host = PreyGameMount.Current;
		try
		{
			places = await host.Effects.Places( kind );
			foreach ( var name in names )
				await host.Effects.PrepareSet( name );
		}
		catch ( Exception e )
		{
			Log.Warning( $"Prey: no effects for {kind.Title}: {e.Message}" );
		}
		await GameTask.MainThread();
		waits = false;
	}

	/// <summary>Some effects at a place, or on something for as long as it's there.</summary>
	internal static EffectPlayer At( Scene scene, Transform at, GameObject follows, float lasts, float size, params string[] effects )
	{
		if ( !Works )
			return null;
		var made = Make( scene, at, "Prey effect" );
		if ( follows is not null )
			made.there = () => follows.IsValid();
		foreach ( var effect in effects )
			made.coming.Add( new Coming { Effect = effect, Where = () => follows.IsValid() ? new Transform( follows.WorldPosition, follows.WorldRotation * at.Rotation ) : follows is null ? made.WorldTransform : null, Lasts = lasts, Size = size, Begins = 0, Patient = true } );
		return made;
	}

	/// <summary>Some effects where something happens.</summary>
	internal static EffectPlayer Burst( Scene scene, Vector3 at, Vector3 along, params string[] effects ) => At( scene, new Transform( at, Rotation.LookAt( along ) ), null, 4, 1, effects );

	/// <summary>The creature's places whose names begin like that, once it knows them.</summary>
	internal string[] PlacesLike( string begins ) => places is null ? Array.Empty<string>() : places.Keys.Where( x => x.StartsWith( begins, StringComparison.OrdinalIgnoreCase ) ).ToArray();
	internal Vector3? PlaceOf( string place ) => Follow( place, global::Transform.Zero )()?.Position;

	/// <summary>All of it stays with what it's on, also what the game would leave behind.</summary>
	internal bool Pinned { get; set; }

	/// <summary>No more of it, but what's in the air may stay.</summary>
	internal void Stop()
	{
		gone = true;
		coming.Clear();
		foreach ( var one in playing )
			one.Run.Stop();
	}

	// ---- What a creature wears

	/// <summary>Has it wear something from now on, for as long as it's to be seen.</summary>
	internal void Wear( string set )
	{
		if ( !worn.Add( set ) )
			return;
		if ( wearing )
			_ = Put( set, 0, 0, set, true, null );
	}

	internal void Shed( string set )
	{
		if ( worn.Remove( set ) )
			End( set );
	}

	internal void Shed()
	{
		worn.Clear();
		wearing = false;
		End( null );
	}

	void End( string key )
	{
		coming.RemoveAll( x => key is null ? x.Key is not null : x.Key == key );
		foreach ( var one in playing )
		{
			if ( key is null ? one.Key is not null : one.Key == key )
				one.Run.Stop();
		}
	}

	bool wearing;

	/// <summary>What it's on is gone, one way or another.</summary>
	internal Action Leaving { get; set; }

	/// <summary>Shows a set once.</summary>
	/// <param name="lasts">How long to have it go on, for those that would never end.</param>
	/// <param name="during">It ends when this is no longer so.</param>
	internal void Show( string set, float after = 0, float lasts = 3, Func<bool> during = null ) => _ = Put( set, after, lasts, null, false, during );

	/// <summary>Shows a single effect at one of the creature's places, or in its middle.</summary>
	internal void ShowAt( string effect, string place, float after = 0, float lasts = 3, Func<bool> during = null, float size = 1, float faint = 1 )
		=> coming.Add( new Coming { Effect = effect, Faint = faint, Where = Follow( place, global::Transform.Zero ), Begins = after, Lasts = lasts, Size = size, While = during, Patient = waits } );

	async Task Put( string set, float after, float lasts, string key, bool patient, Func<bool> during )
	{
		TimeUntil begins = after;
		if ( PreyGameMount.Current is not { } host )
			return;
		var all = await host.Effects.Set( set );
		if ( !IsValid || key is not null && !worn.Contains( key ) )
			return;
		foreach ( var one in all )
		{
			// About the game's own axes, X first
			var about = System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitZ, one.Turn.Z.DegreeToRadian() )
				* System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitY, one.Turn.Y.DegreeToRadian() ) * System.Numerics.Quaternion.CreateFromAxisAngle( System.Numerics.Vector3.UnitX, one.Turn.X.DegreeToRadian() );
			coming.Add( new Coming { Key = key, Effect = one.Effect, Where = Follow( one.Place, new Transform( Space.Point( one.Offset ), Space.Turn( about ) ) ), Begins = begins.Relative, Lasts = lasts, Size = 1, Patient = patient, While = during } );
		}
	}

	/// <summary>Where a place on the creature is, and where it was last once that's gone.</summary>
	Func<Transform?> Follow( string place, Transform apart ) => () =>
	{
		if ( on is null || !on.Npc.IsValid() || !on.Renderer.IsValid() )
			return null;
		if ( place is not null && places is not null && places.TryGetValue( place, out var known ) && on.Renderer.TryGetBoneTransform( known.Bone, out var bone ) )
		{
			var at = bone.WithScale( 1 ).ToWorld( known.At );
			return new Transform( at.Position + at.Rotation * apart.Position, at.Rotation * apart.Rotation );
		}
		return new Transform( on.Middle(), on.Npc.WorldRotation * apart.Rotation );
	};

	// ---- As it goes

	protected override void OnPreRender()
	{
		if ( Scene.Camera is not { } camera || !camera.IsValid() || PreyGameMount.Current is not { } host )
			return;
		var eye = camera.WorldPosition;

		if ( on is not null )
		{
			if ( on.Npc.IsValid() )
				WorldTransform = new Transform( on.Middle(), on.Npc.WorldRotation );
			near = eye.Distance( WorldPosition ) < Seen;
			bool wants = !gone && near && there() && on.Shown();
			if ( wants != wearing )
			{
				wearing = wants;
				if ( wants )
				{
					foreach ( var set in worn )
						_ = Put( set, 0, 0, set, true, null );
				}
				else
					End( null );
			}
		}
		if ( !gone && there is not null && !there() )
		{
			// It has a last moment for what comes of its end
			gone = true;
			End( null );
			Leaving?.Invoke();
			foreach ( var one in playing )
			{
				if ( on is null )
					one.Run.Stop();
			}
		}

		Begin( host );
		float delta = MathF.Min( Time.Delta, 0.1f );
		if ( delta > 0 )
		{
			foreach ( var one in playing )
			{
				if ( one.Limited && one.Ends || one.While is { } during && !during() )
					one.Run.Stop();
				one.Run.Step( delta, eye );
			}
			for ( int i = playing.Count - 1; i >= 0; i-- )
			{
				if ( playing[i].Run.Done )
				{
					playing[i].Run.End();
					playing.RemoveAt( i );
				}
			}
		}

		if ( playing.Count == 0 && coming.Count == 0 )
		{
			if ( on is null || gone )
			{
				DestroyGameObject();
				return;
			}
			if ( drawing is not null )
				drawing.RenderingEnabled = false;
			return;
		}

		drawing ??= new EffectDrawing( Scene.SceneWorld, host.Effects.Material );
		drawing.Begin();
		var view = new EffectView( eye, camera.WorldRotation.Right, camera.WorldRotation.Up );
		foreach ( var one in playing )
			one.Run.Draw( drawing, view );
		drawing.Bends = eye.Distance( WorldPosition ) < Bent;
		drawing.Finish();
	}

	void Begin( PreyGameMount host )
	{
		for ( int i = 0; i < coming.Count; i++ )
		{
			var one = coming[i];
			if ( !one.Begins )
				continue;
			if ( one.While is { } during && !during() )
			{
				coming.RemoveAt( i-- );
				continue;
			}
			if ( host.Effects.Get( one.Effect ) is not { } effect )
			{
				// There's none, or it's too late for it by now
				if ( host.Effects.Knows( one.Effect ) || !one.Patient && one.Begins.Relative < -0.7f || one.Begins.Relative < -8 && one.Key is null )
					coming.RemoveAt( i-- );
				continue;
			}
			coming.RemoveAt( i-- );
			var last = one.Where() ?? WorldTransform;
			var where = one.Where;
			playing.Add( new Playing
			{
				Key = one.Key, Limited = one.Lasts > 0, Ends = one.Lasts, While = one.While,
				Run = new EffectRun( Scene, GameObject, effect, () => last = where() ?? last ) { Size = one.Size, Faint = one.Faint, Pinned = Pinned },
			} );
		}
	}

	/// <summary>How many particles there are, for tests.</summary>
	internal int Count => playing.Sum( x => x.Run.Count );
	internal string Doing => string.Join( " ", playing.GroupBy( x => x.Run.Name ).Select( x => $"{x.Key}:{x.Sum( y => y.Run.Count )}" ) );

	protected override void OnDisabled()
	{
		foreach ( var one in playing )
			one.Run.End();
		playing.Clear();
		drawing?.Remove();
		drawing = null;
	}
}
