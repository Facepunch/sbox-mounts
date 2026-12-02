using System;

namespace Source1;

[Sandbox.ModelEditor.GameData( "source_flex_rules" ), Hide]
public sealed class ModelFlexRules
{
	public record struct Controller( string Name, float Min, float Max );
	public record struct Operation( int Code, int Operand );
	public record struct Rule( int Destination, Operation[] Operations );

	internal static string DelayedName( string name ) => name + "_delayed";

	public record struct Shape( string Name, int Descriptor, Vector4 Range )
	{
		internal float Weight( float value )
		{
			if ( value <= Range.x || value >= Range.w ) return 0;
			if ( value < Range.y ) return (value - Range.x) / (Range.y - Range.x);
			if ( value > Range.z ) return (Range.w - value) / (Range.w - Range.z);
			return 1;
		}
	}

	public record struct Lid( int EyeIndex, int Destination, int Down, int Neutral, int Up, Vector3 Angles, float Radius )
	{
		internal float Height( ReadOnlySpan<float> weights, Vector2 axes )
		{
			float angle = weights[Down] * Angles.x + weights[Neutral] * Angles.y + weights[Up] * Angles.z;
			return Radius * (axes.x * MathF.Sin( angle ) + axes.y * MathF.Cos( angle ));
		}
	}

	public record struct Eye( string Bone, Vector3 Origin, Vector3 Up, Vector3 Forward, float Offset, float Scale )
	{
		internal static (Vector3 Forward, Vector3 Right, Vector3 Up) GetAxes( Vector3 forward, Vector3 up, float offset )
		{
			var right = Vector3.Cross( forward, up ).Normal;
			forward = (forward + right * (2 * offset)).Normal;
			right = Vector3.Cross( forward, up ).Normal;
			return (forward, right, Vector3.Cross( right, forward ).Normal);
		}
	}

	public Eye[] Eyes { get; set; }
	public float MaxEyeDeflection { get; set; }
	public Lid[] Eyelids { get; set; }
	public Shape[] Shapes { get; set; }
	public Controller[] Controllers { get; set; }
	public string[] Descriptors { get; set; }
	public Rule[] Rules { get; set; }

	// Rules run in model order: a descriptor can depend on an earlier descriptor.
	internal void Evaluate( ReadOnlySpan<float> controllers, Span<float> weights )
	{
		weights.Clear();
		Span<float> stack = stackalloc float[32];
		foreach ( var rule in Rules )
		{
			int depth = 0;
			foreach ( var (code, arg) in rule.Operations )
			{
				if ( code is >= 1 and <= 3 )
				{
					if ( depth == stack.Length ) break;
					stack[depth++] = code switch
					{
						1 => BitConverter.Int32BitsToSingle( arg ),
						2 => controllers[arg],
						_ => weights[arg]
					};
				}
				else if ( code == 8 && depth > 0 ) stack[depth - 1] = -stack[depth - 1];
				else if ( code is 4 or 5 or 6 or 7 or 13 or 14 )
				{
					if ( depth < 2 ) break;
					var right = stack[--depth];
					ref var left = ref stack[depth - 1];
					left = code switch
					{
						4 => left + right,
						5 => left - right,
						6 => left * right,
						7 => right > 0.0001f ? left / right : 0,
						13 => MathF.Max( left, right ),
						_ => MathF.Min( left, right )
					};
				}
			}
			if ( depth == 1 ) weights[rule.Destination] = stack[0];
		}
	}

	internal void ApplyEyelids( Span<float> weights, ReadOnlySpan<Vector2> lidAxes )
	{
		// Eye projection replaces the immediate lid descriptors after the delayed weights have been sampled.
		foreach ( var lid in Eyelids ) weights[lid.Destination] = lid.Height( weights, lidAxes.IsEmpty ? new Vector2( 1, 0 ) : lidAxes[lid.EyeIndex] );
	}
}
