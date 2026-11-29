using System;
using System.Collections.Generic;
using System.Linq;

namespace TpLab.Flux.FX.Editor.Compilation.Definitions
{
    /// <summary>
    /// UnityのShader target要求です。演算順序や数値精度を保証する指定ではありません。
    /// </summary>
    public enum FluxParticleShaderTarget
    {
        /// <summary>
        /// Passの既定値を使用します。
        /// </summary>
        Inherit = 0,
        /// <summary>
        /// Unity target 3.5
        /// </summary>
        Target35 = 35,
        /// <summary>
        /// Unity target 4.0
        /// </summary>
        Target40 = 40,
        /// <summary>
        /// Unity target 4.5
        /// </summary>
        Target45 = 45,
        /// <summary>
        /// Unity target 4.6
        /// </summary>
        Target46 = 46,
        /// <summary>
        /// Unity target 5.0
        /// </summary>
        Target50 = 50
    }

    /// <summary>
    /// OperationまたはProviderのHLSLが必要とするコンパイル機能です。
    /// 実際に組み込まれるPass全体へ適用し、別のShader StageやResource Bindingは追加しません。
    /// include内の依存機能も宣言者が含めます。HLSLの静的解析は行いません。
    /// </summary>
    public sealed class FluxParticleShaderRequirements
    {
        /// <summary>
        /// 最低targetの要求
        /// </summary>
        public FluxParticleShaderTarget MinimumTarget { get; }

        /// <summary>
        /// Unityのrequireトークン。変更不可・重複なし・順序確定済み
        /// </summary>
        public IReadOnlyList<string> Features { get; }

        /// <summary>
        /// HLSL実装の機能要求を作成します。不明な要求はPass解決時に利用元とともに拒否します。
        /// </summary>
        /// <param name="minimumTarget">最低target。InheritはPass既定値</param>
        /// <param name="features">Unity 2022.3のrequireトークン。キーワード条件や任意pragmaは不可</param>
        public FluxParticleShaderRequirements(FluxParticleShaderTarget minimumTarget = FluxParticleShaderTarget.Inherit,
            IEnumerable<string> features = null)
        {
            MinimumTarget = minimumTarget;
            Features = Array.AsReadOnly((features ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal)
                .OrderBy(value => value, StringComparer.Ordinal).ToArray());
        }
    }
}
