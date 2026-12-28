using System;
using System.Buffers.Binary;
using System.Runtime.CompilerServices;

namespace Source1;

// A sequence's IK rule holds the end bone of a chain relative
// to another bone, which is how hands stay on a weapon that is animated on a bone of its own; a release rule
// lets the chain go. A lock keeps an end bone where it was while a layer is added on top.
// Ground rules are resolved against scene collision when the NPC is drawn.
internal sealed partial class MdlFile
{
	// mstudioikrule_t types
	private const int IkSelf = 1;
	private const int IkWorld = 2;
	private const int IkGround = 3;
	private const int IkRelease = 4;
	private const int IkAttachment = 5;
	private const int IkUnlatch = 6;

	// Avoid solving a chain stretched to within about a degree of straight.
	private const float StraightChain = 0.9998f;

	internal static Vector3 LimitReach( Vector3 target, Vector3 animated, float upper, float lower )
	{
		var far = (upper + lower) * StraightChain;
		var near = MathF.Max( MathF.Abs( upper - lower ) * 1.15f, MathF.Min( upper, lower ) * 0.15f );
		if ( target.LengthSquared > far * far ) return target.Normal * far;
		if ( target.LengthSquared < near * near ) return animated.Normal * near;
		return target;
	}

	/// <summary>Three bones from the root joint to the end bone, in the owning MDL's bone indices. End is -1 for an unusable chain.</summary>
	internal readonly record struct IkChain( string Name, int Root, int Middle, int End, Vector3 KneeDirection );

	private IkChain[] ReadIkChains( byte[] data )
	{
		if ( _header.NumIkChains is < 0 or > 64 )
			throw new InvalidDataException( "Invalid IK chain count." );
		var chains = new IkChain[_header.NumIkChains];
		for ( var i = 0; i < chains.Length; i++ )
		{
			// mstudioikchain_t: name offset, link type, link count, link offset
			var offset = checked((int)(_header.IkChainOffset + i * 16L));
			var entry = data.AsSpan( offset, 16 );
			var name = ReadRelativeString( data, offset, BinaryPrimitives.ReadInt32LittleEndian( entry ) );
			chains[i] = new( name, -1, -1, -1, default );
			if ( BinaryPrimitives.ReadInt32LittleEndian( entry[8..] ) != 3 )
				continue;
			// mstudioiklink_t: bone, knee direction, unused vector
			var links = data.AsSpan( offset + BinaryPrimitives.ReadInt32LittleEndian( entry[12..] ), 3 * 28 );
			var root = BinaryPrimitives.ReadInt32LittleEndian( links );
			var middle = BinaryPrimitives.ReadInt32LittleEndian( links[28..] );
			var end = BinaryPrimitives.ReadInt32LittleEndian( links[56..] );
			if ( (uint)root < BoneCount && (uint)middle < BoneCount && (uint)end < BoneCount )
				chains[i] = new( name, root, middle, end, Vector96( links[4..] ) );
		}
		return chains;
	}

	// One mstudioikrule_t and where its error stream lives.
	private readonly record struct IkRuleData( byte[] Buffer, int RegionStart, int RegionLength, int Offset, int Type, int Chain, int Bone,
		int FirstFrame, int ErrorIndex, int CompressedIndex, float Start, float Peak, float Tail, float End )
	{
		public ReadOnlySpan<byte> Region => Buffer.AsSpan( RegionStart, RegionLength );
		public Vector3 Ground => Vector96( Region[(Offset + 20)..] ); // height, radius, floor
	}

	private IkRuleData? ReadIkRule( AnimationFile file, int animationIndex, StudioAnimDesc animation, int rule )
	{
		const int size = 152;
		var data = file.Data;
		var buffer = data;
		var start = 0;
		var length = data.Length;
		var descriptor = _header.LocalAnimIndex + (long)animationIndex * AnimationSize;
		long offset;
		if ( animation.IkRuleIndex != 0 )
		{
			offset = descriptor + animation.IkRuleIndex;
		}
		else if ( animation.AnimBlockIkRuleIndex == 0 )
		{
			return null;
		}
		else if ( animation.AnimBlock == 0 )
		{
			offset = descriptor + animation.AnimBlockIkRuleIndex;
		}
		else
		{
			if ( animation.AnimBlock < 0 || animation.AnimBlock >= _header.NumAnimBlocks )
				return null;
			var extent = data.AsSpan( checked((int)(_header.AnimBlockOffset + animation.AnimBlock * 8L)), 8 );
			buffer = file.Blocks();
			start = BinaryPrimitives.ReadInt32LittleEndian( extent );
			length = BinaryPrimitives.ReadInt32LittleEndian( extent[4..] ) - start;
			if ( start < 0 || length < 0 || start + length > buffer.Length )
				throw new InvalidDataException( "Invalid animation block extent." );
			offset = animation.AnimBlockIkRuleIndex;
		}
		var at = checked((int)(offset + (long)rule * size));
		var entry = buffer.AsSpan( start, length ).Slice( at, size );
		return new( buffer, start, length, at,
			BinaryPrimitives.ReadInt32LittleEndian( entry[4..] ),
			BinaryPrimitives.ReadInt32LittleEndian( entry[8..] ),
			BinaryPrimitives.ReadInt32LittleEndian( entry[12..] ),
			BinaryPrimitives.ReadInt32LittleEndian( entry[68..] ),
			BinaryPrimitives.ReadInt32LittleEndian( entry[72..] ),
			BinaryPrimitives.ReadInt32LittleEndian( entry[60..] ),
			BinaryPrimitives.ReadSingleLittleEndian( entry[76..] ),
			BinaryPrimitives.ReadSingleLittleEndian( entry[80..] ),
			BinaryPrimitives.ReadSingleLittleEndian( entry[84..] ),
			BinaryPrimitives.ReadSingleLittleEndian( entry[88..] ) );
	}

	// How strongly a rule applies at a cycle, ramping in to its peak and out from its tail.
	private static float IkRuleWeight( float start, float peak, float tail, float end, float cycle )
	{
		if ( end > 1 && cycle < start )
			cycle += 1;
		float value;
		if ( cycle < start )
			return 0;
		if ( cycle < peak )
			value = (cycle - start) / (peak - start);
		else if ( cycle < tail )
			return 1;
		else if ( cycle < end )
			value = 1 - (cycle - tail) / (end - tail);
		else
			return 0;
		return value * value * (3 - 2 * value);
	}

	// Where a rule wants the end bone, in the space of the rule's bone.
	private static bool ReadIkError( IkRuleData rule, int frameCount, float cycle, out Vector3 position, out Rotation rotation )
	{
		position = default;
		rotation = Rotation.Identity;
		if ( rule.Type != IkGround && IkRuleWeight( rule.Start, rule.Peak, rule.Tail, rule.End, cycle ) < .0001f )
			return false;

		if ( rule.End > 1 && cycle < rule.Start )
			cycle += 1;
		var at = (frameCount - 1) * (MathF.Min( MathF.Max( cycle, rule.Start ), rule.End ) - rule.Start) + rule.FirstFrame;
		var frame = (int)at;
		var fraction = cycle < rule.Start ? 0 : at - frame;
		var region = rule.Region;
		if ( rule.ErrorIndex != 0 )
		{
			// mstudioikerror_t: position, quaternion
			var entry = region[(rule.Offset + rule.ErrorIndex + (frame - rule.FirstFrame) * 28)..];
			position = Vector96( entry );
			rotation = Quaternion128( entry[12..] );
			if ( fraction >= 0.001f )
			{
				position = Vector3.Lerp( position, Vector96( entry[28..] ), fraction );
				rotation = QuaternionBlend( rotation, Quaternion128( entry[40..] ), fraction );
			}
			return true;
		}
		if ( rule.CompressedIndex == 0 )
			return false;

		// mstudiocompressedikerror_t: six scales, then six offsets to RLE runs of position and Euler angles
		ReadCompressedPose( region, rule.Offset + rule.CompressedIndex, frame - rule.FirstFrame, fraction, out position, out rotation );
		return true;
	}

	private static void ReadCompressedPose( ReadOnlySpan<byte> region, int compressed, int frame, float fraction, out Vector3 position, out Rotation rotation )
	{
		var interpolate = fraction > 0.0001f;
		Span<float> samples = stackalloc float[interpolate ? 2 : 1];
		Span<float> first = stackalloc float[6];
		Span<float> second = stackalloc float[6];
		for ( var channel = 0; channel < 6; channel++ )
		{
			samples.Clear();
			int run = BinaryPrimitives.ReadInt16LittleEndian( region[(compressed + 24 + channel * 2)..] );
			if ( run > 0 )
				DecodeRun( region, compressed + run, frame, samples, BinaryPrimitives.ReadSingleLittleEndian( region[(compressed + channel * 4)..] ) );
			first[channel] = samples[0];
			if ( interpolate ) second[channel] = samples[1];
		}
		position = new Vector3( first[0], first[1], first[2] );
		rotation = AngleQuaternion( first[3], first[4], first[5] );
		if ( interpolate )
		{
			position = Vector3.Lerp( position, new Vector3( second[0], second[1], second[2] ), fraction );
			rotation = QuaternionBlend( rotation, AngleQuaternion( second[3], second[4], second[5] ), fraction );
		}
	}

	private static Rotation Quaternion128( ReadOnlySpan<byte> data ) => new(
		BinaryPrimitives.ReadSingleLittleEndian( data ),
		BinaryPrimitives.ReadSingleLittleEndian( data[4..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[8..] ),
		BinaryPrimitives.ReadSingleLittleEndian( data[12..] ) );

	private static Transform Compose( Transform parent, Transform local )
		=> new( parent.Position + parent.Rotation * local.Position, (parent.Rotation * local.Rotation).Normal );

	private static Transform Relative( Transform parent, Transform world )
	{
		var inverse = parent.Rotation.Inverse;
		return new( inverse * (world.Position - parent.Position), (inverse * world.Rotation).Normal );
	}

	// A rotation from the axes it turns X, Y and Z into.
	private static Rotation FromAxes( Vector3 x, Vector3 y, Vector3 z )
	{
		var trace = x.x + y.y + z.z;
		if ( trace > 0 )
		{
			var s = MathF.Sqrt( trace + 1 ) * 2;
			return new Rotation( (y.z - z.y) / s, (z.x - x.z) / s, (x.y - y.x) / s, s / 4 );
		}
		if ( x.x > y.y && x.x > z.z )
		{
			var s = MathF.Sqrt( 1 + x.x - y.y - z.z ) * 2;
			return new Rotation( s / 4, (y.x + x.y) / s, (z.x + x.z) / s, (y.z - z.y) / s );
		}
		if ( y.y > z.z )
		{
			var s = MathF.Sqrt( 1 + y.y - x.x - z.z ) * 2;
			return new Rotation( (y.x + x.y) / s, s / 4, (z.y + y.z) / s, (z.x - x.z) / s );
		}
		else
		{
			var s = MathF.Sqrt( 1 + z.z - x.x - y.y ) * 2;
			return new Rotation( (z.x + x.z) / s, (z.y + y.z) / s, s / 4, (x.y - y.x) / s );
		}
	}

	// Points the bone's X axis along a direction, keeping its Z axis as near as it can.
	private static Rotation AlignBone( Rotation rotation, Vector3 direction )
	{
		var x = direction.Normal;
		var y = Vector3.Cross( rotation * new Vector3( 0, 0, 1 ), x ).Normal;
		return FromAxes( x, y, Vector3.Cross( x, y ) ).Normal;
	}

	// Bends a three-bone chain so its end bone reaches the target, keeping the middle joint
	// on the side it is on, or on the side the chain's knee direction names. Only the three world transforms change.
	private static bool SolveIkChain( IkChain chain, Vector3 target, Transform[] world, Vector3? kneePosition = null, Vector3? kneeDirection = null )
	{
		var root = world[chain.Root].Position;
		var middle = world[chain.Middle].Position;
		var end = world[chain.End].Position;
		var upper = (middle - root).Length;
		var lower = (end - middle).Length;
		if ( upper < 0.0001f || lower < 0.0001f )
			return false;

		Vector3 knee;
		Vector3 direction;
		if ( kneeDirection is { } lockedDirection )
		{
			knee = (kneePosition ?? middle) - root;
			direction = lockedDirection;
		}
		else if ( chain.KneeDirection.LengthSquared > 0 )
		{
			knee = middle - root;
			direction = world[chain.Root].Rotation * chain.KneeDirection;
		}
		else
		{
			var reach = (end - root).Length;
			// Too straight to tell which way the joint bends.
			if ( reach > (upper + lower) * StraightChain || reach < 0.0001f )
				return false;
			knee = middle - root;
			direction = (knee - (end - root) * (upper / reach)).Normal;
		}

		var foot = target - root;
		// Exaggerate the knee target so nearly straight chains still bend the right way.
		var kneeTarget = knee + direction * (MathF.Max( upper + lower, foot.Length - MathF.Min( upper, lower ) ) * 100);
		foot = LimitReach( foot, end - root, upper, lower );

		// Two-link solve: the joint lies at distance `along` on the line to the target and `aside` towards the knee target.
		var reachLength = foot.Length;
		var x = foot / reachLength;
		var y = (kneeTarget - x * Vector3.Dot( kneeTarget, x )).Normal;
		var along = (reachLength + (upper * upper - lower * lower) / reachLength) / 2;
		if ( !(along > reachLength - lower && along < upper) )
			return false;
		var aside = MathF.Sqrt( upper * upper - along * along );
		var joint = x * along + y * aside;

		world[chain.Root] = new Transform( root, AlignBone( world[chain.Root].Rotation, joint ) );
		world[chain.Middle] = new Transform( root + joint, AlignBone( world[chain.Middle].Rotation, foot - joint ) );
		world[chain.End] = new Transform( root + foot, world[chain.End].Rotation );
		return true;
	}

	/// <summary>An IK rule gathered while posing: where a chain's end bone should be, relative to a master bone.</summary>
	private readonly record struct IkRule( int Type, int Chain, int Bone, Vector3 Position, Rotation Rotation, float Weight, float RuleWeight, Vector3 Ground, float Latch, float Release );

	private sealed partial class AnimationImporter
	{
		// The master model's usable IK chains.
		private IkChain[] chains;
		private readonly List<int> groundChains = [];
		private readonly HashSet<(AnimationSource, int)> inspectedGround = [];

		private void FindGroundChains( AnimationSource source, int index )
		{
			var seq = source.Sequences[index];
			if ( seq.NumIkRules <= 0 || chains.Length == 0 ) return;
			for ( var y = 0; y < seq.GroupSize2; y++ )
			for ( var x = 0; x < seq.GroupSize; x++ )
			{
				var id = source.Animation( index, x, y );
				if ( !inspectedGround.Add( (source, id) ) ) continue;
				var anim = source.Mdl.ReadAnimationDescriptor( source.Data, id );
				for ( var i = 0; i < Math.Min( anim.NumIkRules, 64 ); i++ )
				{
					if ( source.Mdl.ReadIkRule( source.File, id, anim, i ) is not { Type: IkGround } rule ) continue;
					var chain = MasterChain( source, rule.Chain );
					if ( chain >= 0 && !groundChains.Contains( chain ) ) groundChains.Add( chain );
				}
			}
		}

		private void BakeGround( Transform[] framePose, List<IkRule>[] context, int frame, int count, ref Dictionary<string, float[][]> tracks )
		{
			for ( var i = 0; i < groundChains.Count; i++ )
			{
				var chain = groundChains[i];
				IkRule contact = default;
				float weight = 0, latch = 0;
				foreach ( var rule in context[chain] )
				{
					if ( rule.Type == IkGround )
					{
						var blend = rule.RuleWeight;
						if ( weight == 0 || blend == 1 )
						{
							contact = rule;
							latch = rule.Latch * blend;
						}
						else
						{
							contact = contact with
							{
								Position = Vector3.Lerp( contact.Position, rule.Position, blend ),
								Rotation = Rotation.Slerp( contact.Rotation, rule.Rotation, blend ),
								Ground = Vector3.Lerp( contact.Ground, rule.Ground, blend ),
								Release = MathX.Lerp( contact.Release, rule.Release, blend )
							};
							latch = MathF.Min( latch, rule.Latch );
						}
						weight = MathX.Lerp( weight, rule.Weight, rule.RuleWeight );
					}
					else if ( rule.Type == IkRelease || rule.Type == IkUnlatch )
					{
						latch = rule.Latch > 0 ? 0 : MathF.Min( latch, 1 - rule.Weight );
						if ( rule.Type == IkRelease ) weight *= 1 - rule.Weight * rule.RuleWeight;
					}
				}

				if ( weight <= 0 || contact.Ground.x <= 0 ) continue;
				// Blend the contact offset independently of the animated leg.
				framePose[framePose.Length - groundChains.Count + i] = new Transform( contact.Position, contact.Rotation );
				tracks ??= new();
				var bone = master._boneNames[chains[chain].End];
				if ( !tracks.TryGetValue( bone, out var samples ) )
					tracks[bone] = samples = GroundFoot.Channels.Select( _ => new float[count] ).ToArray();
				samples[0][frame] = weight;
				samples[1][frame] = contact.Ground.x;
				samples[2][frame] = contact.Ground.y;
				samples[3][frame] = contact.Ground.z;
				samples[4][frame] = latch;
				samples[5][frame] = contact.Release;
			}
		}

		private List<IkRule>[] NewIkContext()
		{
			if ( chains.Length == 0 )
				return null;
			var context = new List<IkRule>[chains.Length];
			for ( var i = 0; i < context.Length; i++ )
			{
				context[i] = [];
			}
			return context;
		}

		// A chain of an included MDL names a chain of the master model.
		private int MasterChain( AnimationSource source, int chain )
		{
			if ( (uint)chain >= source.File.IkChains.Length )
				return -1;
			if ( source == sources[0] )
				return chains[chain].End < 0 ? -1 : chain;
			var name = source.File.IkChains[chain].Name;
			return Array.FindIndex( chains, x => x.End >= 0 && x.Name.Equals( name, StringComparison.OrdinalIgnoreCase ) );
		}

		private const int BlendCorners = 4;

		// The animations a sequence blends at the pose parameters, with their weights.
		private int GetBlendedAnimations( AnimationSource source, int index, (int X, int Y)? cell, Dictionary<string, float> parameters,
			Span<(int Animation, float Weight)> result )
		{
			var x = cell is { } pinned ? (Index: pinned.X, Weight: 0f) : LocalPoseParameter( source, index, 0, parameters );
			var y = cell is { } pinnedRow ? (Index: pinnedRow.Y, Weight: 0f) : LocalPoseParameter( source, index, 1, parameters );
			var count = 0;
			for ( var corner = 0; corner < BlendCorners; corner++ )
			{
				var weight = ((corner & 1) == 0 ? 1 - x.Weight : x.Weight) * ((corner & 2) == 0 ? 1 - y.Weight : y.Weight);
				if ( weight > 0 )
					result[count++] = (source.Animation( index, x.Index + (corner & 1), y.Index + (corner >> 1) ), weight);
			}
			return count;
		}

		// Gathers the sequence's IK rules at a cycle. A rule at full weight
		// replaces what the chain had; a full release just clears it.
		private void AddIkRules( PoseBuffers buffers, List<IkRule>[] context, AnimationSource source, int index, float cycle, float weight, (int X, int Y)? cell, Dictionary<string, float> parameters )
		{
			var sequence = source.Sequences[index];
			if ( context is null || sequence.NumIkRules is <= 0 or > 64 )
				return;
			if ( !float.IsFinite( cycle ) )
				cycle = 0;
			if ( cycle < 0 || cycle >= 1 )
				cycle = (sequence.Flags & SequenceLooping) != 0 ? cycle - MathF.Floor( cycle ) : Math.Clamp( cycle, 0, 0.9999f );
			try
			{
				Span<(int Animation, float Weight)> buffer = stackalloc (int, float)[BlendCorners];
				var animations = buffer[..GetBlendedAnimations( source, index, cell, parameters, buffer )];
				var rules = buffers.IkRules[..animations.Length];
				for ( var i = 0; i < sequence.NumIkRules; i++ )
				{
					if ( !SequenceIkRule( source, animations, rules, i, cycle, out var rule ) )
						continue;
					var chain = MasterChain( source, rule.Chain );
					if ( chain < 0 )
						continue;
					var bone = (uint)rule.Bone < source.MasterBone.Length ? source.MasterBone[rule.Bone] : -1;
					if ( rule.Type == IkSelf && rule.Bone >= 0 && bone < 0 )
						continue;
					rule = rule with { Chain = chain, Bone = bone, RuleWeight = weight };
					if ( rule.RuleWeight * rule.Weight > 0.999f && rule.Type != IkUnlatch )
					{
						context[chain].Clear();
					}
					context[chain].Add( rule );
				}
			}
			catch ( Exception e ) when ( IsDataError( e ) )
			{
				// Invalid IK data leaves the animated pose as it is.
			}
		}

		// One rule blended over the sequence's animations.
		private bool SequenceIkRule( AnimationSource source, ReadOnlySpan<(int Animation, float Weight)> animations,
			Span<(IkRuleData Rule, int FrameCount, float Weight)> rules, int index, float cycle, out IkRule result )
		{
			result = default;
			float start = 0, peak = 0, tail = 0, end = 0, previousStart = 0;
			var ruleCount = -1;
			for ( var i = 0; i < rules.Length; i++ )
			{
				var animation = source.Mdl.ReadAnimationDescriptor( source.Data, animations[i].Animation );
				if ( ruleCount < 0 )
					ruleCount = animation.NumIkRules;
				if ( index >= animation.NumIkRules || animation.NumIkRules != ruleCount )
					return false;
				if ( source.Mdl.ReadIkRule( source.File, animations[i].Animation, animation, index ) is not { } rule )
					return false;
				rules[i] = (rule, animation.NumFrames, animations[i].Weight);
				// Rules of blended animations may start on either side of the loop point.
				var shift = 0f;
				if ( i > 0 )
					shift = rule.Start - previousStart > 0.5f ? -1 : rule.Start - previousStart < -0.5f ? 1 : 0;
				else
					previousStart = rule.Start;
				start += (rule.Start + shift) * animations[i].Weight;
				peak += (rule.Peak + shift) * animations[i].Weight;
				tail += (rule.Tail + shift) * animations[i].Weight;
				end += (rule.End + shift) * animations[i].Weight;
			}
			if ( rules.Length == 0 )
				return false;
			if ( start > 1 )
			{
				start -= 1;
				peak -= 1;
				tail -= 1;
				end -= 1;
			}
			if ( start < 0 )
			{
				start += 1;
				peak += 1;
				tail += 1;
				end += 1;
			}
			var weight = IkRuleWeight( start, peak, tail, end, cycle );
			if ( weight <= 0.001f )
			{
				var anim = source.Mdl.ReadAnimationDescriptor( source.Data, animations[0].Animation );
				if ( rules[0].Rule.Type != IkGround || (anim.Flags & SequenceLooping) == 0 || end - start <= .75f ) return false;
				weight = .001f;
				cycle = end - .001f;
			}

			var position = Vector3.Zero;
			var ground = Vector3.Zero;
			float total = 0;
			float x = 0, y = 0, z = 0, w = 0;
			foreach ( var (rule, frameCount, ruleWeight) in rules )
			{
				if ( rule.Type == IkGround ) ground += rule.Ground * ruleWeight;
				if ( rule.Type is not (IkSelf or IkWorld or IkGround or IkAttachment) )
				{
					total += ruleWeight;
					continue;
				}
				if ( !ReadIkError( rule, frameCount, cycle, out var p, out var q ) )
					continue;
				total += ruleWeight;
				position += p * ruleWeight;
				var sign = x * q.x + y * q.y + z * q.z + w * q.w < 0 ? -ruleWeight : ruleWeight;
				x += q.x * sign;
				y += q.y * sign;
				z += q.z * sign;
				w += q.w * sign;
			}
			if ( total <= .0001f ) return false;
			if ( total < .999f ) position /= total;
			var length = MathF.Sqrt( x * x + y * y + z * z + w * w );
			var rotation = length > 0.0001f ? new Rotation( x / length, y / length, z / length, w / length ) : Rotation.Identity;
			if ( end > 1 && cycle < start ) cycle += 1;
			float latch = cycle >= peak && cycle < end ? weight : 0;
			float release = cycle > tail && cycle < end ? (cycle - tail) / (end - tail) : 0;
			result = new( rules[0].Rule.Type, rules[0].Rule.Chain, rules[0].Rule.Bone, position, rotation, weight, 1, ground, latch, release );
			return float.IsFinite( position.x ) && float.IsFinite( position.y ) && float.IsFinite( position.z );
		}

		// Each release blends the existing grip towards the animated end bone.
		private void RecordReleases( List<IkRule>[] context, int frame, int frameCount, ref Dictionary<string, float[]> tracks )
		{
			for ( var i = 0; i < context.Length; i++ )
			{
				float release = 0, unlatch = 0;
				foreach ( var rule in context[i] )
				{
					if ( rule.Type is not (IkRelease or IkUnlatch) ) continue;
					unlatch = MathF.Max( unlatch, rule.Latch > 0 ? 1 : rule.Weight );
					if ( rule.Type == IkRelease ) release += (1 - release) * rule.Weight * rule.RuleWeight;
				}
				if ( unlatch <= 0 && release <= 0 ) continue;
				var bone = master._boneNames[chains[i].End];
				tracks ??= new();
				if ( release > 0 ) Sample( tracks, SourceAnimations.ReleaseChannel( bone ), release );
				if ( unlatch > 0 && groundChains.Contains( i ) ) Sample( tracks, SourceAnimations.UnlatchChannel( bone ), unlatch );
			}
			void Sample( Dictionary<string, float[]> channels, string name, float value )
			{
				if ( !channels.TryGetValue( name, out var samples ) ) channels[name] = samples = new float[frameCount];
				samples[frame] = value;
			}
		}

		private Transform[] WorldPose( Transform[] pose, PoseBuffers buffers )
		{
			var world = buffers.World;
			var done = buffers.Visited;
			Array.Clear( world );
			Array.Clear( done );
			void Build( int bone, int depth )
			{
				if ( done[bone] )
					return;
				done[bone] = true;
				var parent = master.Bones[bone].Parent;
				if ( (uint)parent >= pose.Length || depth > pose.Length )
				{
					world[bone] = new Transform( pose[bone].Position, pose[bone].Rotation );
					return;
				}
				Build( parent, depth + 1 );
				world[bone] = Compose( world[parent], pose[bone] );
			}
			for ( var bone = 0; bone < pose.Length; bone++ )
			{
				Build( bone, 0 );
			}
			return world;
		}

		// A bone's parent-space transform from the world transforms.
		private void WriteBone( Transform[] pose, Transform[] world, int bone )
		{
			var parent = master.Bones[bone].Parent;
			pose[bone] = (uint)parent < pose.Length ? Relative( world[parent], world[bone] ) : world[bone];
		}

		// Once every layer is in, moves each chain with rules to its target.
		private void SolveIk( Transform[] pose, PoseBuffers buffers, List<IkRule>[] context )
		{
			if ( context is null || context.All( rules => !rules.Exists( rule => rule.Type == IkSelf ) ) )
				return;
			var world = WorldPose( pose, buffers );
			Span<Transform> targets = stackalloc Transform[chains.Length];
			Span<float> weights = stackalloc float[chains.Length];
			weights.Clear();
			for ( var chain = 0; chain < chains.Length; chain++ )
			{
				if ( chains[chain].End < 0 )
					continue;
				targets[chain] = world[chains[chain].End];
				foreach ( var rule in context[chain] )
				{
					var weight = rule.Weight * rule.RuleWeight;
					Transform goal;
					if ( rule.Type == IkSelf )
					{
						var local = new Transform( rule.Position, rule.Rotation );
						goal = rule.Bone >= 0 ? Compose( world[rule.Bone], local ) : local;
						weights[chain] = weights[chain] * (1 - weight) + weight;
					}
					else if ( rule.Type == IkRelease )
					{
						// Moves the target back towards where the animation has the bone.
						goal = world[chains[chain].End];
					}
					else
					{
						continue;
					}
					targets[chain] = new Transform( Vector3.Lerp( targets[chain].Position, goal.Position, weight ),
						Rotation.Slerp( targets[chain].Rotation, goal.Rotation, weight ) );
				}
			}
			for ( var chain = 0; chain < chains.Length; chain++ )
			{
				if ( weights[chain] <= 0 || !SolveIkChain( chains[chain], targets[chain].Position, world ) )
					continue;
				world[chains[chain].End] = new Transform( world[chains[chain].End].Position, targets[chain].Rotation );
				WriteBone( pose, world, chains[chain].End );
				WriteBone( pose, world, chains[chain].Middle );
				WriteBone( pose, world, chains[chain].Root );
			}
		}

		private readonly record struct IkLock( int Chain, float PositionWeight, float RotationWeight, Transform End, Vector3 KneePosition, Vector3 KneeDirection );

		private (int Chain, float Position, float LocalRotation) ReadIkLock( AnimationSource source, int index, int lockIndex )
		{
			var entry = source.SequenceData( index, source.Sequences[index].IkLockIndex + lockIndex * 32L, 32 );
			return (MasterChain( source, BinaryPrimitives.ReadInt32LittleEndian( entry ) ),
				BinaryPrimitives.ReadSingleLittleEndian( entry[4..] ), BinaryPrimitives.ReadSingleLittleEndian( entry[8..] ));
		}

		// Remembers where the locked chains' end bones are before a layer is added.
		private IkLock[] RecordIkLocks( AnimationSource source, int index, Transform[] pose, PoseBuffers buffers )
		{
			var sequence = source.Sequences[index];
			if ( sequence.NumIkLocks is <= 0 or > 64 || chains.Length == 0 )
				return null;
			var world = WorldPose( pose, buffers );
			var locks = new List<IkLock>();
			for ( var i = 0; i < sequence.NumIkLocks; i++ )
			{
				// mstudioiklock_t: chain, position weight, local rotation weight, flags
				var (chain, position, rotation) = ReadIkLock( source, index, i );
				if ( chain < 0 )
					continue;
				var knee = chains[chain].KneeDirection.LengthSquared > 0 ? world[chains[chain].Root].Rotation * chains[chain].KneeDirection : Vector3.Zero;
				locks.Add( new( chain, position, rotation,
					world[chains[chain].End], world[chains[chain].Middle].Position, knee ) );
			}
			return locks.Count > 0 ? locks.ToArray() : null;
		}

		// After the layer, pulls each locked end bone back to where it was.
		private void SolveIkLocks( Transform[] pose, PoseBuffers buffers, IkLock[] locks )
		{
			foreach ( var ikLock in locks )
			{
				var chain = chains[ikLock.Chain];
				var world = WorldPose( pose, buffers );
				var target = Vector3.Lerp( world[chain.End].Position, ikLock.End.Position, Math.Clamp( ikLock.PositionWeight, 0, 1 ) );
				if ( ikLock.KneeDirection.LengthSquared > 0 )
					SolveIkChain( chain, target, world, ikLock.KneePosition, ikLock.KneeDirection );
				else
					SolveIkChain( chain, target, world );
				// The end bone takes the orientation it had, then eases back to its animated local rotation.
				var animated = pose[chain.End].Rotation;
				world[chain.End] = new Transform( world[chain.End].Position, ikLock.End.Rotation );
				WriteBone( pose, world, chain.End );
				pose[chain.End].Rotation = Rotation.Slerp( pose[chain.End].Rotation, animated, Math.Clamp( ikLock.RotationWeight, 0, 1 ) );
				WriteBone( pose, world, chain.Middle );
				WriteBone( pose, world, chain.Root );
			}
		}

		// A chain is held when, with the whole sequence posed, one rule at full weight is all it has.
		private static bool HoldsChain( List<IkRule> rules, out IkRule rule )
		{
			rule = rules.Count == 1 ? rules[0] : default;
			return rules.Count == 1 && rule.Type == IkSelf && rule.Bone >= 0 && rule.Weight * rule.RuleWeight > 0.999f;
		}

		private string IkBoneName( (int Chain, int Bone) target ) => target.Bone < 0 ? $"ik_lock:{chains[target.Chain].Name}"
			: $"ik_target:{chains[target.Chain].Name}:{master._boneNames[target.Bone]}";

		private SourceModelSequenceData.IkTarget[] LayerLocks( AnimationSource source, int index )
		{
			var count = source.Sequences[index].NumIkLocks;
			if ( count is <= 0 or > 64 ) return [];
			var result = new List<SourceModelSequenceData.IkTarget>();
			for ( var i = 0; i < count; i++ )
			{
				var (chain, position, rotation) = ReadIkLock( source, index, i );
				if ( chain < 0 || position != 1 || rotation != 0 ) continue;
				var target = (chain, -1);
				if ( !ikBones.Contains( target ) ) ikBones.Add( target );
				result.Add( new() { Bone = master._boneNames[chains[chain].End], TargetBone = IkBoneName( target ) } );
			}
			return result.ToArray();
		}

		// What the sequence holds with IK, for a consumer that layers sequences at runtime and has to solve
		// them on the final pose. Each target is a bone added to the skeleton as a child of the
		// bone the rule is relative to; the clips animate it to where the chain's end bone belongs.
		private SourceModelSequenceData.IkTarget[] IkTargets( AnimationSource source, int index, SourceModelSequenceData.LayerRamp? ramp )
		{
			if ( chains.Length == 0 )
				return [];
			// Only a hold that lasts the whole sequence is offered: a consumer cannot tell when a hand lets go.
			var held = new int[chains.Length];
			var buffers = new PoseBuffers( bind.Length );
			foreach ( var cycle in new[] { 0f, 0.25f, 0.5f, 0.75f, 0.9999f } )
			{
				var context = NewIkContext();
				var phase = ramp is { } timed ? MathX.Lerp( timed.Peak, timed.Tail, cycle ) : cycle;
				Accumulate( null, buffers, source, index, phase, 1, 0, null, NoParameters, ik: context );
				for ( var chain = 0; chain < held.Length; chain++ )
				{
					var bone = HoldsChain( context[chain], out var rule ) ? rule.Bone : -1;
					held[chain] = cycle == 0 || held[chain] == bone ? bone : -1;
				}
				if ( held.All( x => x < 0 ) )
					return [];
			}
			var targets = new List<SourceModelSequenceData.IkTarget>();
			for ( var chain = 0; chain < held.Length; chain++ )
			{
				if ( held[chain] < 0 )
					continue;
				if ( !ikBones.Contains( (chain, held[chain]) ) )
					ikBones.Add( (chain, held[chain]) );
				targets.Add( new() { Bone = master._boneNames[chains[chain].End], TargetBone = IkBoneName( (chain, held[chain]) ) } );
			}
			return targets.ToArray();
		}

		// A frame with the IK target bones behind the model's own: each sits where its rule puts the chain's
		// end bone, in the space of the bone it is a child of.
		private Transform[] WithIkBones( Transform[] pose, PoseBuffers buffers, List<IkRule>[] context, bool delta = false )
		{
			var contacts = 2 * groundChains.Count;
			if ( ikBones.Count == 0 && contacts == 0 ) return pose;
			var frame = new Transform[pose.Length + ikBones.Count + contacts];
			Array.Fill( frame, Transform.Zero, pose.Length + ikBones.Count, contacts );
			pose.CopyTo( frame, 0 );
			Transform[] world = null;
			for ( var i = 0; i < ikBones.Count; i++ )
			{
				if ( ikBones[i].Bone < 0 && context is not null && !delta )
				{
					world ??= WorldPose( pose, buffers );
					frame[pose.Length + i] = world[chains[ikBones[i].Chain].End];
					continue;
				}
				var rules = context?[ikBones[i].Chain];
				frame[pose.Length + i] = rules is [var rule] && rule.Type == IkSelf && rule.Bone == ikBones[i].Bone
					? new Transform( rule.Position, rule.Rotation ) : Transform.Zero;
			}
			if ( delta || context is null ) return frame;

			var slot = pose.Length + ikBones.Count;
			foreach ( var chain in groundChains )
			{
				world ??= WorldPose( pose, buffers );
				frame[slot++] = world[0].ToLocal( world[chains[chain].End] );
			}
			return frame;
		}
	}
}
