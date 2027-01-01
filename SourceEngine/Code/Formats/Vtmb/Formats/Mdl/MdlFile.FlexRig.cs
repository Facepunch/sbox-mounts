using System;
using System.IO;

namespace Source1.Vtmb;

/// <summary>
/// The facial rig the game evaluates at draw time: flex controllers (what expressions and phonemes write), flex rules (postfix
/// programs from controllers to flex descriptors) and the per-model phoneme blend window. See the Elysium RE notes,
/// <c>docs/vtmb/facial_animation.md</c>.
/// </summary>
internal sealed partial class MdlFile
{
	private const int FlexControllerStride = 20;
	private const int FlexRuleStride = 12;
	private const int FlexOpStride = 8;

	public readonly record struct FlexController( string Type, string Name, float Min, float Max );

	/// <summary>One rule operation. <see cref="Index"/> and <see cref="Value"/> are the same four bytes read both ways.</summary>
	public readonly record struct FlexOp( int Op, int Index, float Value );

	public readonly record struct FlexRule( int FlexDesc, FlexOp[] Ops );

	public IReadOnlyList<FlexController> FlexControllers { get; private set; } = [];
	public IReadOnlyList<FlexRule> FlexRules { get; private set; } = [];

	/// <summary>
	/// The two floats at studiohdr +232/+236: the clamp on a phoneme's blend width, in seconds. The client's
	/// <c>SetupWeights</c> reads them; models with no face carry zeros.
	/// </summary>
	public Vector2 PhonemeFilter { get; private set; }

	private void ReadFlexRig( Image image )
	{
		PhonemeFilter = new Vector2( image.Float( 232 ), image.Float( 236 ) );

		var controllerCount = image.Int( 352 );
		var controllerIndex = image.Int( 356 );
		var ruleCount = image.Int( 360 );
		var ruleIndex = image.Int( 364 );

		if ( controllerCount <= 0 )
			return;

		image.Validate( controllerIndex, controllerCount, FlexControllerStride, "flex controller" );
		var controllers = new FlexController[controllerCount];
		for ( var i = 0; i < controllerCount; i++ )
		{
			var record = controllerIndex + (long)i * FlexControllerStride;
			controllers[i] = new FlexController(
				image.RelativeString( record, image.Int( record ) ),
				image.RelativeString( record, image.Int( record + 4 ) ),
				image.Float( record + 12 ),
				image.Float( record + 16 ) );
		}
		FlexControllers = controllers;

		if ( ruleCount <= 0 )
			return;

		image.Validate( ruleIndex, ruleCount, FlexRuleStride, "flex rule" );
		var rules = new FlexRule[ruleCount];
		for ( var i = 0; i < ruleCount; i++ )
		{
			var record = ruleIndex + (long)i * FlexRuleStride;
			var flex = image.Int( record );
			var count = image.Int( record + 4 );
			var opBase = record + image.Int( record + 8 );
			if ( flex < 0 || flex >= _header.NumFlexDesc )
				throw new InvalidDataException( "Flex rule targets a missing flex descriptor." );
			image.Validate( opBase, count, FlexOpStride, "flex rule operation" );
			var ops = new FlexOp[count];
			for ( var j = 0; j < count; j++ )
			{
				var op = opBase + (long)j * FlexOpStride;
				ops[j] = new FlexOp( image.Int( op ), image.Int( op + 4 ), image.Float( op + 4 ) );
			}
			rules[i] = new FlexRule( flex, ops );
		}
		FlexRules = rules;
	}
}
