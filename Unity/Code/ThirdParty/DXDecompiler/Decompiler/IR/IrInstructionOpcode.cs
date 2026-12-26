using DXDecompiler.Chunks;
using DXDecompiler.Chunks.Shex;

namespace DXDecompiler.Decompiler.IR
{
	public enum IrInstructionOpcode
	{
		[NumberType(NumberType.Float)]
		[DxbcDescription("+")]
		Add,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("&&")]
		And,

		[DxbcDescription("break")]
		Break,

		[DxbcDescription("breakc")]
		BreakC,

		[DxbcDescription("call")]
		Call,

		[DxbcDescription("callc")]
		CallC,

		[DxbcDescription("case")]
		Case,

		[DxbcDescription("continue")]
		Continue,

		[DxbcDescription("continuec")]
		ContinueC,

		[DxbcDescription("cut")]
		Cut,

		[DxbcDescription("default")]
		Default,

		[DxbcDescription("deriv_rtx")]
		DerivRtx,

		[DxbcDescription("deriv_rty")]
		DerivRty,

		[DxbcDescription("discard")]
		Discard,

		[NumberType(NumberType.Float)]
		[DxbcDescription("div")]
		Div,

		[NumberType(NumberType.Float)]
		[DxbcDescription("dp2")]
		Dp2,

		[NumberType(NumberType.Float)]
		[DxbcDescription("dp3")]
		Dp3,

		[NumberType(NumberType.Float)]
		[DxbcDescription("dp4")]
		Dp4,

		[DxbcDescription("else")]
		Else,

		[DxbcDescription("emit")]
		Emit,

		[DxbcDescription("emitThenCut")]
		EmitThenCut,

		[DxbcDescription("endif")]
		EndIf,

		[DxbcDescription("endloop")]
		EndLoop,

		[DxbcDescription("endswitch")]
		EndSwitch,

		[NumberType(NumberType.Float)]
		[DxbcDescription("==")]
		Eq,

		[NumberType(NumberType.Float)]
		[DxbcDescription("exp")]
		Exp,

		[NumberType(NumberType.Float)]
		[DxbcDescription("frc")]
		Frc,

		[DxbcDescription("ftoi")]
		FtoI,

		[DxbcDescription("ftou")]
		FtoU,

		[NumberType(NumberType.Float)]
		[DxbcDescription(">=")]
		Ge,

		[NumberType(NumberType.Int)]
		[DxbcDescription("iadd")]
		IAdd,

		[DxbcDescription("if")]
		If,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ieq")]
		IEq,

		[NumberType(NumberType.Int)]
		[DxbcDescription(">=")]
		IGe,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ilt")]
		ILt,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imad")]
		IMad,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imax")]
		IMax,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imin")]
		IMin,

		[NumberType(NumberType.Int)]
		[DxbcDescription("*")]
		IMul,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ine")]
		INe,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ineg")]
		INeg,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ishl")]
		IShl,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ishr")]
		IShr,

		[DxbcDescription("itof")]
		ItoF,

		[DxbcDescription("label")]
		Label,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("ld")]
		Ld,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("ldms")]
		LdMs,

		[NumberType(NumberType.Float)]
		[DxbcDescription("log")]
		Log,

		[DxbcDescription("loop")]
		Loop,

		[NumberType(NumberType.Float)]
		[DxbcDescription("<")]
		Lt,

		[NumberType(NumberType.Float)]
		[DxbcDescription("mad")]
		Mad,

		[NumberType(NumberType.Float)]
		[DxbcDescription("min")]
		Min,

		[NumberType(NumberType.Float)]
		[DxbcDescription("max")]
		Max,

		CustomData,

		[DxbcDescription("mov")]
		Mov,

		[DxbcDescription("movc")]
		MovC,

		[NumberType(NumberType.Float)]
		[DxbcDescription("*")]
		Mul,

		[NumberType(NumberType.Float)]
		[DxbcDescription("!=")]
		Ne,

		[DxbcDescription("nop")]
		Nop,

		[DxbcDescription("not")]
		Not,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("or")]
		Or,

		[DxbcDescription("resinfo")]
		Resinfo,

		[DxbcDescription("ret")]
		Ret,

		[DxbcDescription("retc")]
		RetC,

		[NumberType(NumberType.Float)]
		[DxbcDescription("round_ne")]
		RoundNe,

		[NumberType(NumberType.Float)]
		[DxbcDescription("round_ni")]
		RoundNi,

		[NumberType(NumberType.Float)]
		[DxbcDescription("round_pi")]
		RoundPi,

		[NumberType(NumberType.Float)]
		[DxbcDescription("round_z")]
		RoundZ,

		[NumberType(NumberType.Float)]
		[DxbcDescription("rsq")]
		Rsq,

		[NumberType(NumberType.Float)]
		[DxbcDescription("Sample")]
		Sample,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sample_c")]
		SampleC,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sample_c_lz")]
		SampleCLz,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sample_l")]
		SampleL,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sample_d")]
		SampleD,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sample_b")]
		SampleB,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sqrt")]
		Sqrt,

		[NumberType(NumberType.Float)]
		[DxbcDescription("switch")]
		Switch,

		[NumberType(NumberType.Float)]
		[DxbcDescription("sincos")]
		Sincos,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("udiv")]
		UDiv,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("<")]
		ULt,

		[NumberType(NumberType.UInt)]
		[DxbcDescription(">=")]
		UGe,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("umul")]
		UMul,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("umad")]
		UMad,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("umax")]
		UMax,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("umin")]
		UMin,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("ushr")]
		UShr,

		[DxbcDescription("utof")]
		Utof,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("xor")]
		Xor,

		[DxbcDescription("dcl_resource")]
		DclResource,

		[DxbcDescription("dcl_constantbuffer")]
		DclConstantBuffer,

		[DxbcDescription("dcl_sampler")]
		DclSampler,

		[DxbcDescription("dcl_indexrange")]
		DclIndexRange,

		[DxbcDescription("dcl_outputtopology")]
		DclGsOutputPrimitiveTopology,

		[DxbcDescription("dcl_inputprimitive")]
		DclGsInputPrimitive,

		[DxbcDescription("dcl_maxout")]
		DclMaxOutputVertexCount,

		[DxbcDescription("dcl_input")]
		DclInput,

		[DxbcDescription("dcl_input_sgv")]
		DclInputSgv,

		[DxbcDescription("dcl_input_siv")]
		DclInputSiv,

		[DxbcDescription("dcl_input_ps")]
		DclInputPs,

		[DxbcDescription("dcl_input_ps_sgv")]
		DclInputPsSgv,

		[DxbcDescription("dcl_input_ps_siv")]
		DclInputPsSiv,

		[DxbcDescription("dcl_output")]
		DclOutput,

		[DxbcDescription("dcl_output_sgv")]
		DclOutputSgv,

		[DxbcDescription("dcl_output_siv")]
		DclOutputSiv,

		[DxbcDescription("dcl_temps")]
		DclTemps,

		[DxbcDescription("dcl_indexableTemp")]
		DclIndexableTemp,

		[DxbcDescription("dcl_globalFlags")]
		DclGlobalFlags,

		/// <summary>
		/// This marks the end of D3D10.0 opcodes
		/// </summary>
		D3D10Count,

		// DX 10.1 op codes

		[DxbcDescription("lod")]
		Lod,

		[DxbcDescription("gather4")]
		Gather4,

		[DxbcDescription("samplepos")]
		SamplePos,

		[DxbcDescription("sampleinfo")]
		SampleInfo,

		/// <summary>
		/// This marks the end of D3D10.1 opcodes
		/// </summary>
		D3D10_1Count,

		// DX 11 op codes

		/// <summary>
		/// Token marks beginning of HS sub-shader
		/// </summary>
		[DxbcDescription("hs_decls")]
		HsDecls,

		/// <summary>
		/// Token marks beginning of HS sub-shader
		/// </summary>
		[DxbcDescription("hs_control_point_phase")]
		HsControlPointPhase,

		/// <summary>
		/// Token marks beginning of HS sub-shader
		/// </summary>
		[DxbcDescription("hs_fork_phase")]
		HsForkPhase,

		/// <summary>
		/// Token marks beginning of HS sub-shader
		/// </summary>
		[DxbcDescription("hs_join_phase")]
		HsJoinPhase,

		[DxbcDescription("emit_stream")]
		EmitStream,

		[DxbcDescription("cut_stream")]
		CutStream,

		// TODO: Finish descriptions.
		EmitThenCutStream,

		[DxbcDescription("fcall")]
		InterfaceCall,

		[DxbcDescription("bufinfo")]
		Bufinfo,

		[DxbcDescription("deriv_rtx_coarse")]
		RtxCoarse,

		[DxbcDescription("deriv_rtx_fine")]
		RtxFine,

		[DxbcDescription("deriv_rty_coarse")]
		RtyCoarse,

		[DxbcDescription("deriv_rty_fine")]
		RtyFine,

		[DxbcDescription("gather4_c")]
		Gather4C,

		[DxbcDescription("gather4_po")]
		Gather4Po,

		[DxbcDescription("gather4_po_c")]
		Gather4PoC,

		[DxbcDescription("rcp")]
		Rcp,

		[NumberType(NumberType.Float)]
		F32ToF16,

		[NumberType(NumberType.Float)]
		F16ToF32,

		[NumberType(NumberType.UInt)]
		UAddC,

		[NumberType(NumberType.UInt)]
		USubB,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("countbits")]
		CountBits,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("firstbit_hi")]
		FirstBitHi,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("firstbit_lo")]
		FirstBitLo,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("firstbit_shi")]
		FirstBitSHi,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("ubfe")]
		UBfe,

		[NumberType(NumberType.Int)]
		[DxbcDescription("ibfe")]
		IBfe,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("bfi")]
		Bfi,

		[DxbcDescription("bfrev")]
		BfRev,

		[DxbcDescription("swapc")]
		SwapC,

		[DxbcDescription("dcl_stream")]
		DclStream,

		[DxbcDescription("dcl_function_body")]
		DclFunctionBody,

		[DxbcDescription("dcl_function_table")]
		DclFunctionTable,

		[DxbcDescription("dcl_interface")]
		DclInterface,

		[DxbcDescription("dcl_input_control_point_count")]
		DclInputControlPointCount,

		[DxbcDescription("dcl_output_control_point_count")]
		DclOutputControlPointCount,

		[DxbcDescription("dcl_tessellator_domain")]
		DclTessDomain,

		[DxbcDescription("dcl_tessellator_partitioning")]
		DclTessPartitioning,

		[DxbcDescription("dcl_tessellator_output_primitive")]
		DclTessOutputPrimitive,

		[DxbcDescription("dcl_hs_max_tessfactor")]
		DclHsMaxTessFactor,

		[DxbcDescription("dcl_hs_fork_phase_instance_count")]
		DclHsForkPhaseInstanceCount,

		[DxbcDescription("dcl_hs_join_phase_instance_count")]
		DclHsJoinPhaseInstanceCount,

		[DxbcDescription("dcl_thread_group")]
		DclThreadGroup,

		[DxbcDescription("dcl_uav_typed")]
		DclUnorderedAccessViewTyped,

		[DxbcDescription("dcl_uav_raw")]
		DclUnorderedAccessViewRaw,

		[DxbcDescription("dcl_uav_structured")]
		DclUnorderedAccessViewStructured,

		[DxbcDescription("dcl_tgsm_raw")]
		DclThreadGroupSharedMemoryRaw,

		[DxbcDescription("dcl_tgsm_structured")]
		DclThreadGroupSharedMemoryStructured,

		[DxbcDescription("dcl_resource_raw")]
		DclResourceRaw,

		[DxbcDescription("dcl_resource_structured")]
		DclResourceStructured,

		[DxbcDescription("ld_uav_typed")]
		LdUavTyped,

		[DxbcDescription("store_uav_typed")]
		StoreUavTyped,

		[DxbcDescription("ld_raw")]
		LdRaw,

		[DxbcDescription("store_raw")]
		StoreRaw,

		[DxbcDescription("ld_structured")]
		LdStructured,

		[DxbcDescription("store_structured")]
		StoreStructured,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_and")]
		AtomicAnd,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_or")]
		AtomicOr,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_xor")]
		AtomicXor,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_cmp_store")]
		AtomicCmpStore,

		[NumberType(NumberType.Int)]
		[DxbcDescription("atomic_iadd")]
		AtomicIAdd,

		[NumberType(NumberType.Int)]
		[DxbcDescription("atomic_imax")]
		AtomicIMax,

		[NumberType(NumberType.Int)]
		[DxbcDescription("atomic_imin")]
		AtomicIMin,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_umax")]
		AtomicUMax,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("atomic_umin")]
		AtomicUMin,

		[DxbcDescription("imm_atomic_alloc")]
		ImmAtomicAlloc,

		[DxbcDescription("imm_atomic_consume")]
		ImmAtomicConsume,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imm_atomic_iadd")]
		ImmAtomicIAdd,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_and")]
		ImmAtomicAnd,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_or")]
		ImmAtomicOr,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_xor")]
		ImmAtomicXor,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_exch")]
		ImmAtomicExch,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_cmp_exch")]
		ImmAtomicCmpExch,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imm_atomic_imax")]
		ImmAtomicIMax,

		[NumberType(NumberType.Int)]
		[DxbcDescription("imm_atomic_imin")]
		ImmAtomicIMin,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_umax")]
		ImmAtomicUMax,

		[NumberType(NumberType.UInt)]
		[DxbcDescription("imm_atomic_umin")]
		ImmAtomicUMin,

		[DxbcDescription("sync")]
		Sync,

		[NumberType(NumberType.Double)]
		[DxbcDescription("dadd")]
		DAdd,

		[NumberType(NumberType.Double)]
		[DxbcDescription("dmax")]
		DMax,

		[NumberType(NumberType.Double)]
		[DxbcDescription("dmin")]
		DMin,

		[NumberType(NumberType.Double)]
		[DxbcDescription("*")]
		DMul,

		[NumberType(NumberType.Double)]
		[DxbcDescription("==")]
		DEq,

		[NumberType(NumberType.Double)]
		[DxbcDescription(">=")]
		DGe,

		[NumberType(NumberType.Double)]
		[DxbcDescription("<")]
		DLt,

		[NumberType(NumberType.Double)]
		[DxbcDescription("!=")]
		DNe,

		[NumberType(NumberType.Double)]
		[DxbcDescription("dmov")]
		DMov,

		[NumberType(NumberType.Double)]
		[DxbcDescription("dmovc")]
		DMovC,

		[DxbcDescription("dtof")]
		DToF,
		[DxbcDescription("ftod")]
		FToD,
		[DxbcDescription("eval_snapped")]
		EvalSnapped,
		[DxbcDescription("eval_sample_index")]
		EvalSampleIndex,
		[DxbcDescription("eval_centroid")]
		EvalCentroid,
		[DxbcDescription("dcl_gsinstances")]
		DclGsInstanceCount,

		[DxbcDescription("abort")]
		Abort,

		DebugBreak,

		/// <summary>
		/// This marks the end of D3D11.0 opcodes
		/// </summary>
		D3D11_0Count,

		[DxbcDescription("ddiv")]
		Ddiv,
		[DxbcDescription("dfma")]
		Dfma,
		[DxbcDescription("drcp")]
		Drcp,

		[DxbcDescription("msad")]
		Msad,

		[DxbcDescription("dtoi")]
		Dtoi,
		[DxbcDescription("dtou")]
		Dtou,
		[DxbcDescription("itod")]
		Itod,
		[DxbcDescription("utod")]
		Utod,

		/// <summary>
		/// This marks the end of D3D11.1 opcodes
		/// </summary>
		D3D11_1Count,

		[DxbcDescription("gather4_s")]
		Gather4S,

		[DxbcDescription("gather4_c_s")]
		Gather4CS,

		[DxbcDescription("gather4_po_s")]
		Gather4PoS,

		[DxbcDescription("gather4_po_c_s")]
		Gather4PoCS,

		[DxbcDescription("ld_s")]
		LdS,

		[DxbcDescription("ldms_s")]
		LdMsS,

		[DxbcDescription("ld_uav_typed_s")]
		LdUavTypedS,

		[DxbcDescription("ld_raw_s")]
		LdRawS,

		[DxbcDescription("ld_structured_s")]
		LdStructuredS,

		[DxbcDescription("sample_l_s")]
		SampleLS,

		[DxbcDescription("sample_c_lz_s")]
		SampleCLzS,

		[DxbcDescription("sample_cl_s")]
		SampleClS,

		[DxbcDescription("sample_b_cl_s")]
		SampleBClS,

		[DxbcDescription("sample_d_cl_s")]
		SampleDClS,

		[DxbcDescription("sample_c_cl_s")]
		SampleCClS,

		[DxbcDescription("check_access_fully_mapped")]
		CheckAccessFullyMapped,

		/// <summary>
		/// This marks the end of WDDM 1.3 opcodes
		/// </summary>
		D3DWDDM1_3Count,


		NotImplemented = 1000,
		Comment,
		Saturate,
		DxilBranch,
		DxilLabel,
	}
}
