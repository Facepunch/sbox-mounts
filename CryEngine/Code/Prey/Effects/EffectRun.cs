using System;
using System.Collections.Generic;
using System.Linq;
using Sandbox;
using Prey.Formats;
using Numerics = System.Numerics;

namespace Prey.Effects;

/// <summary>One particle.</summary>
internal sealed class EffectBit
{
	public Vector3 At, Way;
	public Rotation Turn;
	public float Age, Life, Size, Aspect, Alpha, Stretch, Roll, Spin, Drag, Gravity, Wander, Swirl, SwirlSpeed, Seed, Tail, Wide, High, Deep, Yaw, YawSpin;
	public Vector3 Color, Up;
	public int Tile, Number;
	public bool Flipped, Hit, Gone;

	/// <summary>What it lies on.</summary>
	public Vector3 Normal;
	public List<EffectSource> Trailing;
	public float Old => Life > 0 ? MathF.Min( Age / Life, 1 ) : 0;
}

/// <summary>Where one kind of particle comes from.</summary>
internal sealed class EffectSource
{
	const int Most = 220;
	readonly EffectRun run;
	public readonly EffectPart Part;
	readonly EffectBit parent;
	readonly Transform apart;
	readonly float delay, lasts, again;
	Transform before, now;
	float age, owed, going;
	bool begun, burst;
	int number;
	public readonly List<EffectBit> Bits = new();
	PointLight light;

	public EffectSource( EffectRun run, EffectPart part, Transform at, EffectBit parent )
	{
		(this.run, Part, this.parent, before, now) = (run, part, parent, at, at);
		apart = at;
		var layer = part.Layer;
		delay = layer.Delay.Start( Chance, 0 );
		lasts = layer.Lasts.Start( Chance, 0 );
		again = layer.Again.Start( Chance, 0 );
		going = parent?.Way.Length ?? 0;
	}

	static float Chance => Game.Random.Float();

	/// <summary>Either way, as much as that.</summary>
	static float Either( float much ) => (Chance * 2 - 1) * much;

	/// <summary>Nothing more comes of it.</summary>
	public bool Over { get; private set; }
	public Transform Now => now;
	public bool Empty => Over && Bits.Count == 0;

	bool Ends => run.Stopped || parent is { Gone: true };

	public void Step( float dt, Vector3 eye )
	{
		var layer = Part.Layer;
		before = now;
		now = parent is not null ? new Transform( parent.At, parent.Way.LengthSquared > 1 ? Rotation.LookAt( parent.Way ) : apart.Rotation ) : run.At;
		age += dt;

		if ( !Over )
		{
			if ( Ends )
				Over = true;
			else if ( age >= delay )
				Give( dt, eye );
		}
		Move( dt );
	}

	void Give( float dt, Vector3 eye )
	{
		var layer = Part.Layer;
		float since = age - delay;
		if ( !begun )
		{
			begun = true;
			since = 0;
		}
		// It starts over, or it's through
		if ( again > 0 && since >= MathF.Max( again, 0.02f ) )
		{
			age = delay;
			since = 0;
			burst = false;
		}
		bool through = lasts > 0 && since > lasts;
		if ( through && again <= 0 )
		{
			// One that nothing comes from may still be there for others
			Over = true;
			return;
		}
		if ( through || layer.Count.Nothing )
			return;

		float far = eye.Distance( now.Position ) / Space.Metre;
		if ( layer.Seen > 0 && far > layer.Seen * 1.5f || layer.SeenFrom > 1.5f && far < layer.SeenFrom )
			return;

		float strength = lasts > 0 ? since / lasts : 0;
		if ( !layer.Continuous )
		{
			if ( burst )
				return;
			burst = true;
			int many = (int)MathF.Round( layer.Count.Start( Chance, strength ) * run.Amount );
			for ( int i = 0; i < Math.Max( many, 1 ) && Bits.Count < Most; i++ )
				Add( 1, 0, strength );
			return;
		}

		// As many as it takes for so many to be there at once
		float life = layer.Life.Base > 0 ? layer.Life.Base * (1 - layer.Life.Random * 0.5f) : lasts > 0 ? lasts : 0;
		if ( life <= 0 )
		{
			// They stay for as long as it does
			if ( Bits.Count == 0 )
			{
				for ( int i = 0; i < Math.Min( (int)MathF.Ceiling( layer.Count.Base ), 30 ); i++ )
					Add( 1, 0, strength );
			}
			return;
		}
		float count = layer.Count.Start( Chance, strength ) * run.Amount;
		owed += count / life * dt;
		if ( layer.Dense > 0 && count > 0 )
			owed += MathF.Min( before.Position.Distance( now.Position ) / MathF.Max( layer.Size.Base * Space.Metre * 2, 1 ) * layer.Dense, 12 );
		int whole = Math.Min( (int)owed, 40 );
		owed -= (int)owed;
		for ( int i = 0; i < whole && Bits.Count < Most; i++ )
		{
			float along = (i + 0.5f) / whole;
			Add( along, dt * (1 - along), strength );
		}
	}

	void Add( float along, float early, float strength )
	{
		var layer = Part.Layer;
		// What goes along with where it comes from is there from the start
		var from = along >= 1 || (layer.Follows || run.Pinned) && parent is null ? now : Transform.Lerp( before, now, along, false );
		var bit = new EffectBit { Seed = Chance, Number = number++, Age = early };
		bit.Life = layer.Life.Base > 0 ? MathF.Max( layer.Life.Start( Chance, strength ), 0.02f ) : lasts > 0 ? lasts : 0;

		// Where, in a box or something rounder
		var place = new Numerics.Vector3( Either( 1 ), Either( 1 ), Either( 1 ) );
		float most = MathF.Max( MathF.Abs( place.X ), MathF.Max( MathF.Abs( place.Y ), MathF.Abs( place.Z ) ) );
		if ( layer.Round > 0 && place.Length() > 0.001f )
			place *= 1 + (most / place.Length() - 1) * layer.Round;
		if ( layer.Hollow > 0 && most > 0.001f )
			place *= (layer.Hollow + (1 - layer.Hollow) * most) / most;
		place *= layer.Spread;
		bit.At = from.Position + from.Rotation * Space.Point( place + layer.Offset ) * run.Size;

		// Which way
		var way = layer.FocusDown ? Vector3.Down : layer.FocusCamera ? (run.Eye - from.Position).Normal : from.Rotation.Forward;
		float focus = layer.FocusAngle.Start( Chance, strength );
		if ( focus != 0 )
		{
			var turn = Rotation.FromAxis( from.Rotation.Forward, layer.FocusTurn.Start( Chance, strength ) ) * Rotation.FromAxis( from.Rotation.Right, focus );
			way = turn * way;
		}
		if ( layer.Outward && place.LengthSquared() > 1e-8f )
			way = (from.Rotation * Space.Direction( place )).Normal;
		float angle = layer.Angle.Base;
		if ( angle > 0 )
		{
			// As likely to go one way as another inside of that
			float widest = MathF.Cos( MathF.Min( angle, 180 ).DegreeToRadian() ), least = MathF.Cos( (angle * (1 - Math.Clamp( layer.Angle.Random, 0, 1 ))).DegreeToRadian() );
			float tilt = MathF.Acos( Math.Clamp( least + (widest - least) * Chance, -1, 1 ) ).RadianToDegree();
			var aside = MathF.Abs( way.z ) > 0.9f ? Vector3.Forward : Vector3.Up;
			way = Rotation.FromAxis( way, Chance * 360 ) * (Rotation.FromAxis( Vector3.Cross( way, aside ).Normal, tilt ) * way);
		}
		bit.Way = way * layer.Speed.Start( Chance, strength ) * Space.Metre * run.Size;
		if ( layer.Inherits != 0 && run.Delta > 0 )
			bit.Way += (parent?.Way ?? (now.Position - before.Position) / run.Delta).ClampLength( 2000 ) * layer.Inherits;
		bit.Up = way;

		bit.Size = layer.Size.Start( Chance, strength ) * Space.Metre * run.Size;
		// What a Mimic leaves behind there fills a whole room of the game's, and would be all over a map
		if ( layer.Facing == ParticleFacing.Surface && run.Name.Contains( "DecontaminationAttack" ) )
			bit.Size = MathF.Min( bit.Size, 1.1f * Space.Metre * run.Size );
		// And an Etheric's fog would look like it hurts several metres further out than it does
		bool ether = layer.Facing == ParticleFacing.Surface && run.Name.Contains( "EthericFog" );
		if ( ether )
			bit.Size *= 0.42f;
		bit.Aspect = layer.Aspect.Start( Chance, strength );
		bit.Wide = layer.Wide.Start( Chance, strength );
		bit.High = layer.High.Start( Chance, strength );
		bit.Deep = layer.Deep.Start( Chance, strength );
		bit.Yaw = layer.FirstAngles.Z + Either( layer.AnyAngles.Z );
		bit.YawSpin = layer.Spin.Z + Either( layer.AnySpin.Z );
		bit.Alpha = layer.Alpha.Start( Chance, strength );
		bit.Stretch = layer.Stretch.Start( Chance, strength );
		bit.Tail = layer.Tail.Start( Chance, strength );
		bit.Drag = layer.Drag.Start( Chance, strength );
		bit.Gravity = layer.Gravity.Start( Chance, strength ) * 9.81f * Space.Metre;
		bit.Wander = layer.Wander.Start( Chance, strength ) * Space.Metre * run.Size;
		bit.Swirl = layer.Swirl.Start( Chance, strength ) * Space.Metre * run.Size;
		bit.SwirlSpeed = layer.SwirlSpeed.Start( Chance, strength );
		bit.Roll = layer.FirstAngles.Y + Either( layer.AnyAngles.Y );
		bit.Spin = layer.Spin.Y + Either( layer.AnySpin.Y );
		bit.Turn = from.Rotation;
		if ( layer.Facing == ParticleFacing.Free )
			bit.Turn *= Rotation.FromAxis( Vector3.Right, layer.FirstAngles.X + Either( layer.AnyAngles.X ) ) * Rotation.FromAxis( Vector3.Up, layer.FirstAngles.Z + Either( layer.AnyAngles.Z ) );
		bit.Tile = layer.FirstTile + (layer.Variants > 1 ? Game.Random.Int( 0, layer.Variants - 1 ) * layer.Frames : 0);
		bit.Flipped = layer.Flips > 0 && Chance < layer.Flips;

		var tint = layer.Color;
		if ( layer.AnyColor > 0 )
			tint *= layer.AnyHue ? new Numerics.Vector3( 1 - Chance * layer.AnyColor, 1 - Chance * layer.AnyColor, 1 - Chance * layer.AnyColor ) : new Numerics.Vector3( 1 - Chance * layer.AnyColor );
		bit.Color = new Vector3( tint.X, tint.Y, tint.Z ) * (ether ? 0.3f : 1);
		if ( ether )
			bit.Alpha *= 0.6f;

		if ( layer.Facing == ParticleFacing.Surface && !Land( bit ) )
			return;
		Bits.Add( bit );
		foreach ( var part in Part.AtStart )
			(bit.Trailing ??= new()).Add( run.Begin( part, new Transform( bit.At, from.Rotation ), bit ) );
	}

	/// <summary>Puts a stain where there's something for it to be on.</summary>
	bool Land( EffectBit bit )
	{
		var normal = parent is { Hit: true } ? parent.Normal : apart.Rotation.Up.z < 0.5f && parent is null ? apart.Rotation.Forward : Vector3.Up;
		const float near = 0.8f * Space.Metre;
		var hit = run.Scene.Trace.Ray( bit.At + normal * near * 0.5f, bit.At - normal * near ).IgnoreDynamic().WithoutTags( "npc" ).Run();
		if ( !hit.Hit || hit.StartedSolid )
			return false;
		bit.Normal = hit.Normal;
		bit.At = hit.EndPosition + hit.Normal * (0.3f + 0.3f * bit.Seed);
		bit.Way = Vector3.Zero;
		bit.Hit = true;
		return true;
	}

	void Move( float dt )
	{
		var layer = Part.Layer;
		bool follows = (layer.Follows || run.Pinned) && parent is null && (now.Position != before.Position || now.Rotation != before.Rotation);
		var turned = follows && layer.FollowsTurn ? now.Rotation * before.Rotation.Inverse : Rotation.Identity;
		var push = Space.Point( layer.Push );
		int kept = 0;
		for ( int i = 0; i < Bits.Count; i++ )
		{
			var bit = Bits[i];
			bit.Age += dt;
			// What has no life of its own is there for as long as where it's from
			if ( bit.Life > 0 ? bit.Age >= bit.Life : Over )
			{
				bit.Gone = true;
				foreach ( var part in Part.AtDeath )
					run.Begin( part, new Transform( bit.At, now.Rotation ), bit );
				continue;
			}
			Bits[kept++] = bit;
			if ( follows )
			{
				bit.At = now.Position + turned * (bit.At - before.Position);
				if ( layer.FollowsTurn )
					(bit.Way, bit.Turn, bit.Up) = (turned * bit.Way, turned * bit.Turn, turned * bit.Up);
			}
			if ( bit.Hit && (layer.Stops || layer.Facing == ParticleFacing.Surface) )
				continue;

			float old = bit.Old;
			if ( bit.Gravity != 0 )
				bit.Way += Vector3.Down * bit.Gravity * layer.Gravity.Over( old ) * dt;
			bit.Way += push * dt;
			if ( bit.Wander != 0 )
				bit.Way += Vector3.Random * bit.Wander * layer.Wander.Over( old ) * MathF.Sqrt( dt ) * 1.5f;
			if ( bit.Drag != 0 )
				bit.Way *= MathF.Exp( -bit.Drag * layer.Drag.Over( old ) * dt );
			if ( layer.Drawn && bit.Life > 0 )
				bit.At += (now.Position - bit.At) * Math.Clamp( dt / MathF.Max( bit.Life - bit.Age, dt ), 0, 1 );

			var to = bit.At + bit.Way * dt;
			if ( layer.Collides && !bit.Hit && bit.Way.LengthSquared > 1 && Bits.Count < 60 )
			{
				var hit = run.Scene.Trace.Ray( bit.At, to ).IgnoreDynamic().WithoutTags( "npc" ).Run();
				if ( hit.Hit )
				{
					(bit.Normal, bit.Hit, to) = (hit.Normal, true, hit.EndPosition + hit.Normal * 0.5f);
					foreach ( var part in Part.AtHit )
						run.Begin( part, new Transform( to, Rotation.LookAt( hit.Normal ) ), bit );
					bit.Way = layer.Stops ? Vector3.Zero : (bit.Way - 2 * hit.Normal * bit.Way.Dot( hit.Normal )) * MathF.Max( layer.Bounce, 0.2f );
				}
			}
			bit.At = to;
		}
		Bits.RemoveRange( kept, Bits.Count - kept );
		if ( layer.Light )
			Shine();
	}

	/// <summary>Light that it gives. One for all of them, at the first.</summary>
	void Shine()
	{
		var layer = Part.Layer;
		if ( Bits.Count == 0 || !run.Lights )
		{
			if ( light.IsValid() )
				light.DestroyGameObject();
			light = null;
			return;
		}
		var bit = Bits[0];
		if ( !light.IsValid() )
		{
			light = TyphonEffects.Light( run.Holder, global::Color.Black, 1, 10 );
			if ( !light.IsValid() )
				return;
		}
		float old = bit.Old, bright = layer.LightStrength.Start( bit.Seed, 0 ) * layer.LightStrength.Over( old ) * bit.Alpha * layer.Alpha.Over( old );
		var over = layer.ColorOver( old );
		light.WorldPosition = bit.At;
		light.Radius = Math.Clamp( layer.LightRadius.Start( bit.Seed, 0 ) * layer.LightRadius.Over( old ) * Space.Metre * run.Size, 1, 1200 );
		if ( light.Radius < 1.6f * Space.Metre )
		{
			// One that's both small and bright would be seen to end
			light.Radius *= 2.2f;
			bright *= 0.2f;
		}
		light.LightColor = new Color( bit.Color.x * over.X, bit.Color.y * over.Y, bit.Color.z * over.Z ) * MathF.Min( 2.2f * MathF.Sqrt( MathF.Max( bright, 0 ) ), 12 );
	}

	public void End()
	{
		if ( light.IsValid() )
			light.DestroyGameObject();
		light = null;
		Bits.Clear();
		Over = true;
	}

	// ---- How they look

	/// <summary>Adds what's to be drawn of them.</summary>
	public void Draw( EffectDrawing into, in EffectView view )
	{
		if ( Part.Look is not { } look || Bits.Count == 0 )
			return;
		var layer = Part.Layer;
		if ( layer.Ribbon )
		{
			DrawRibbon( into, look, view );
			return;
		}
		foreach ( var bit in Bits )
		{
			if ( !Shade( bit, look, view, out var corner ) )
				continue;
			float old = bit.Old, size = bit.Size * layer.Size.Over( old );
			float wide = size * bit.Aspect * layer.Aspect.Over( old ) * bit.Wide * layer.Wide.Over( old ), high = size * bit.High * layer.High.Over( old );
			if ( wide <= 0.01f || high <= 0.01f )
				continue;

			if ( look.Shape is { } shape )
			{
				// These lie flat, and turn about what goes up through them
				var lies = Rotation.FromYaw( bit.Yaw + bit.YawSpin * bit.Age );
				var scale = new Vector3( wide, high, size * bit.Deep * layer.Deep.Over( old ) );
				EffectCorner Corner( int i ) => corner with { Position = bit.At + lies * (new Vector3( shape[i].At.X, shape[i].At.Y, -shape[i].At.Z ) * scale), Where = new Vector4( shape[i].Uv.X, shape[i].Uv.Y, corner.Where.z, bit.Seed ) };
				for ( int i = 0; i + 2 < shape.Length; i += 3 )
				{
					var third = Corner( i + 2 );
					into.Add( look, Corner( i ), Corner( i + 1 ), third, third );
				}
				continue;
			}

			var at = bit.At;
			var see = (at - view.Eye).Normal;
			Vector3 right, up;
			float roll = bit.Roll + bit.Spin * bit.Age;
			float speed = bit.Way.Length;
			var way = speed > 0.5f ? bit.Way / speed : bit.Up;
			switch ( layer.Facing )
			{
				case ParticleFacing.Free:
					var turn = bit.Turn;
					(right, up) = layer.AlongVelocity ? (Vector3.Cross( way, bit.Turn.Right + Vector3.Random * 0.001f ).Normal, way) : (turn.Right, turn.Up);
					break;
				case ParticleFacing.Velocity:
					Beside( way, out right, out up );
					break;
				case ParticleFacing.Surface:
					Beside( bit.Normal, out right, out up );
					break;
				case ParticleFacing.Upright:
					up = layer.AlongVelocity || speed > 0.5f ? way : bit.Turn.Up;
					right = Vector3.Cross( see, up ).Normal;
					break;
				default:
					(right, up) = (view.Right, view.Up);
					if ( layer.AlongVelocity || bit.Stretch > 0 )
					{
						var flat = way - see * way.Dot( see );
						if ( flat.LengthSquared > 0.0001f )
						{
							up = flat.Normal;
							right = Vector3.Cross( see, up ).Normal;
						}
					}
					break;
			}
			if ( roll != 0 )
			{
				float sin = MathF.Sin( roll.DegreeToRadian() ), cos = MathF.Cos( roll.DegreeToRadian() );
				(right, up) = (right * cos + up * sin, up * cos - right * sin);
			}

			if ( bit.Swirl != 0 )
			{
				float around = (bit.Seed * 360 + bit.SwirlSpeed * bit.Age).DegreeToRadian();
				at += (right * MathF.Cos( around ) + up * MathF.Sin( around )) * bit.Swirl * layer.Swirl.Over( old );
			}
			float longer = bit.Stretch > 0 ? speed * bit.Stretch * layer.Stretch.Over( old ) * MathF.Min( layer.High.Over( old ), 1 ) * 0.5f : 0;
			if ( bit.Tail > 0 )
			{
				float tail = speed * MathF.Min( bit.Tail * layer.Tail.Over( old ), bit.Age );
				longer += tail * 0.5f;
				at -= way * tail * 0.5f;
			}
			high += MathF.Min( longer, 200 );

			// What it's held by
			at += right * layer.PivotX.Start( bit.Seed, 0 ) * layer.PivotX.Over( old ) * wide + up * layer.PivotY.Start( bit.Seed, 0 ) * layer.PivotY.Over( old ) * high;
			if ( layer.Nearer != 0 )
				at -= see * MathF.Min( layer.Nearer * Space.Metre, view.Eye.Distance( at ) * 0.5f );

			float left = bit.Flipped ? 1 : 0;
			var (r, u) = (right * wide, up * high);
			into.Add( look,
				corner with { Position = at - r + u, Where = new Vector4( left, 0, corner.Where.z, bit.Seed ) }, corner with { Position = at + r + u, Where = new Vector4( 1 - left, 0, corner.Where.z, bit.Seed ) },
				corner with { Position = at + r - u, Where = new Vector4( 1 - left, 1, corner.Where.z, bit.Seed ) }, corner with { Position = at - r - u, Where = new Vector4( left, 1, corner.Where.z, bit.Seed ) } );
		}
	}

	static void Beside( Vector3 normal, out Vector3 right, out Vector3 up )
	{
		right = Vector3.Cross( normal, MathF.Abs( normal.z ) > 0.9f ? Vector3.Forward : Vector3.Up ).Normal;
		up = Vector3.Cross( right, normal ).Normal;
	}

	bool Shade( EffectBit bit, EffectLook look, in EffectView view, out EffectCorner corner )
	{
		var layer = Part.Layer;
		float old = bit.Old, alpha = bit.Alpha * layer.Alpha.Over( old ) * run.Fade;
		corner = default;
		if ( alpha <= 0.002f )
			return false;
		if ( layer.Seen > 0 )
			alpha *= Math.Clamp( 1.5f - view.Eye.Distance( bit.At ) / (layer.Seen * Space.Metre), 0, 1 );

		var (from, over, strength) = layer.ClipAt( alpha );
		if ( strength <= 0.002f || from >= 1 )
			return false;
		// More than all of it isn't seen as that: it would take away more than there is behind it, and turn white
		if ( strength > 1 && !look.Additive )
			(over, strength) = (over / strength, 1);

		// Which picture
		float at = 0, blend = 0;
		int next = 0;
		if ( layer.Frames > 1 )
		{
			at = layer.Rate > 0 ? bit.Age * layer.Rate / layer.Frames : layer.FilmOver( old );
			at = layer.Loops && layer.Rate > 0 ? at - MathF.Floor( at ) : Math.Clamp( at, 0, 1 );
			at *= layer.Rate > 0 && layer.Loops ? layer.Frames : layer.Frames - 0.01f;
			blend = layer.Blends ? at - MathF.Floor( at ) : 0;
			at = MathF.Min( MathF.Floor( at ), layer.Frames - 1 );
			next = layer.Loops ? (int)(at + 1) % layer.Frames : Math.Min( (int)at + 1, layer.Frames - 1 );
		}

		var tint = layer.ColorOver( old );
		var color = bit.Color * new Vector3( tint.X, tint.Y, tint.Z );
		// It glows as strongly as it does itself, or as its picture does
		float glows = EffectLook.Bright( layer.Glows );
		var glow = look.Glow.Length > 0 ? color * look.Glow * (layer.Glows > 0 ? MathF.Max( glows, 1 ) : 1) : color * look.Color * glows;
		if ( look.Additive && glow.Length < 0.001f )
			glow = color * look.Color * 0.6f;
		color *= look.Color;
		corner = new EffectCorner
		{
			Color = new Vector4( color.x, color.y, color.z, strength * run.Faint ),
			Glow = new Vector4( glow.x, glow.y, glow.z, layer.Lit ),
			Where = new Vector4( 0, 0, blend, bit.Seed ),
			Clip = new Vector4( from, over, bit.Tile + (int)at, bit.Tile + next ),
			Kind = look.Kind,
			Bending = look.Bending,
		};
		return true;
	}

	void DrawRibbon( EffectDrawing into, EffectLook look, in EffectView view )
	{
		var layer = Part.Layer;
		int count = Bits.Count + (layer.RibbonToOrigin && !Over ? 1 : 0);
		if ( count < 2 )
			return;

		EffectCorner left = default, right = default;
		// The ends of smoke come to nothing, however close together its last pieces are
		float whole = 0, so = 0;
		bool ends = !look.Additive && !look.Refracts && look.Glow.Length < 0.001f;
		if ( ends )
		{
			for ( int i = 1; i < count; i++ )
				whole += (i < Bits.Count ? Bits[i].At : now.Position).Distance( Bits[i - 1].At );
		}
		bool had = false, clear = false;
		for ( int i = 0; i < count; i++ )
		{
			// The last one is where it all comes from
			var bit = Bits[Math.Min( i, Bits.Count - 1 )];
			bool origin = i >= Bits.Count;
			var at = origin ? now.Position : bit.At;
			var next = i + 1 < Bits.Count ? Bits[i + 1].At : i + 1 < count ? now.Position : at;
			var last = i > 0 ? Bits[i - 1].At : at;
			var along = next - last;
			so += at.Distance( last );
			if ( along.LengthSquared < 0.0001f )
			{
				had = false;
				continue;
			}
			bool seen = Shade( bit, look, view, out var corner );
			// It fades out towards those that can't be seen, or it would look cut off
			if ( !seen && had && !clear )
				corner = left with { Color = left.Color with { w = 0 } };
			float old = bit.Old, wide = bit.Size * layer.Size.Over( old ) * bit.Wide * layer.Wide.Over( old );
			var see = (at - view.Eye).Normal;
			var side = Vector3.Cross( see, along.Normal ).Normal * wide;
			if ( ends )
			{
				float reach = MathF.Max( MathF.Min( wide * 1.5f, whole * 0.35f ), 0.01f ), rest = layer.RibbonToOrigin && !Over ? reach : whole - so;
				corner.Color.w *= Math.Clamp( MathF.Min( so, rest ) / reach, 0, 1 );
			}
			if ( layer.Nearer != 0 )
				at -= see * MathF.Min( layer.Nearer * Space.Metre, view.Eye.Distance( at ) * 0.5f );
			float v = layer.RibbonStretched ? layer.RibbonRepeats * i / (count - 1) : layer.RibbonRepeats * (origin ? bit.Number + 1 : bit.Number);
			var a = corner with { Position = at - side, Where = new Vector4( 0, v, corner.Where.z, 0 ) };
			var b = corner with { Position = at + side, Where = new Vector4( 1, v, corner.Where.z, 0 ) };
			if ( had && clear && seen )
			{
				left = a with { Position = left.Position, Where = left.Where, Color = a.Color with { w = 0 } };
				right = b with { Position = right.Position, Where = right.Where, Color = left.Color };
			}
			if ( had && (seen || !clear) )
				into.Add( look, left, right, b, a );
			(left, right, had, clear) = (a, b, true, !seen);
		}
	}
}

/// <summary>Where it's seen from.</summary>
internal readonly record struct EffectView( Vector3 Eye, Vector3 Right, Vector3 Up );

/// <summary>An effect that's going on, with all that's part of it.</summary>
internal sealed class EffectRun
{
	readonly Func<Transform> where;
	readonly List<EffectSource> sources = new(), fresh = new();

	public Scene Scene { get; }
	public string Name { get; }
	public GameObject Holder { get; }
	public Transform At { get; private set; }
	public Vector3 Eye { get; private set; }
	public float Delta { get; private set; }

	/// <summary>How large it is, how many particles it has, and how much is seen of it, each as a part of what the game has.</summary>
	public float Size { get; init; } = 1;

	/// <summary>How much of it is to be seen: 1 is as in the game.</summary>
	internal float Faint { get; init; } = 1;
	public float Amount { get; init; } = 1;
	public float Fade { get; set; } = 1;
	public bool Lights { get; set; } = true;

	/// <summary>Nothing more comes, but what's there may stay out its time.</summary>
	public bool Stopped { get; private set; }
	public bool Done => sources.Count == 0 && fresh.Count == 0;

	/// <summary>All of it stays with where it comes from.</summary>
	internal bool Pinned { get; init; }

	public EffectRun( Scene scene, GameObject holder, EffectPart effect, Func<Transform> where )
	{
		(Scene, Holder, this.where) = (scene, holder, where);
		At = where();
		Name = effect.Layer.Name;
		Begin( effect, At, null );
	}

	/// <summary>Has more come from somewhere, and all that comes beside it.</summary>
	internal EffectSource Begin( EffectPart part, Transform at, EffectBit parent )
	{
		var source = new EffectSource( this, part, at, parent );
		if ( sources.Count + fresh.Count > 160 )
			return source;
		fresh.Add( source );
		foreach ( var beside in part.Beside )
			Begin( beside, at, parent );
		return source;
	}

	public void Stop() => Stopped = true;

	public void Step( float dt, Vector3 eye )
	{
		(Delta, Eye) = (dt, eye);
		if ( !Stopped )
			At = where();
		sources.AddRange( fresh );
		fresh.Clear();
		foreach ( var source in sources )
			source.Step( dt, eye );
		for ( int i = sources.Count - 1; i >= 0; i-- )
		{
			if ( sources[i].Empty )
			{
				sources[i].End();
				sources.RemoveAt( i );
			}
		}
	}

	public void Draw( EffectDrawing into, in EffectView view )
	{
		foreach ( var source in sources )
			source.Draw( into, view );
	}

	/// <summary>How many particles there are.</summary>
	public int Count => sources.Sum( x => x.Bits.Count );

	public void End()
	{
		foreach ( var source in sources )
			source.End();
		sources.Clear();
		fresh.Clear();
	}
}
