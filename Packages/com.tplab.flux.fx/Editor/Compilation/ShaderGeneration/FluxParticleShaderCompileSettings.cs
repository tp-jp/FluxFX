using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TpLab.Flux.FX.Editor.Compilation.Definitions;

namespace TpLab.Flux.FX.Editor.Compilation.ShaderGeneration
{
    /// <summary>
    /// 1つのPass全体に適用する、解決済みのコンパイル設定です。
    /// 独自RendererでRenderSourceを利用する場合もPragmaSourceを同じHLSLPROGRAMへ出力します。
    /// </summary>
    public sealed class FluxParticleShaderCompileSettings
    {
        static readonly HashSet<string> _supported = new HashSet<string>(StringComparer.Ordinal)
        {
            "interpolators10", "interpolators15", "interpolators32", "integers", "derivatives", "samplelod",
            "fragcoord", "mrt4", "mrt8", "2darray", "cubearray", "instancing", "compute", "randomwrite", "msaatex",
            "sparsetex", "framebufferfetch", "setrtarrayindexfromanyshader", "tesshw"
        };

        /// <summary>
        /// 診断用のPass名
        /// </summary>
        public string PassName { get; }

        /// <summary>
        /// Passのtarget
        /// </summary>
        public FluxParticleShaderTarget Target { get; }

        /// <summary>
        /// targetに加えて出力するrequireトークン
        /// </summary>
        public IReadOnlyList<string> Features { get; }

        /// <summary>
        /// target・requireと明示的な宣言元を含むShader本文。生成物識別にも含めます
        /// </summary>
        public string PragmaSource { get; }

        internal FluxParticleShaderCompileSettings(string passName, FluxParticleShaderTarget target,
            IEnumerable<string> features, IEnumerable<string> declarations)
        {
            PassName = passName;
            Target = target;
            Features = Array.AsReadOnly(features.OrderBy(value => value, StringComparer.Ordinal).ToArray());
            PragmaSource = "#pragma target " + ((int)target / 10.0).ToString("0.0", CultureInfo.InvariantCulture);
            if (Features.Count != 0) PragmaSource += "\n#pragma require " + string.Join(" ", Features);
            foreach (var declaration in declarations)
            {
                PragmaSource += "\n// FluxFX requirements: " + Safe(passName) + " | " + declaration;
            }
        }

        internal static FluxParticleShaderCompileSettings Resolve(string passName,
            IEnumerable<KeyValuePair<string, FluxParticleShaderRequirements>> requests)
        {
            var target = FluxParticleShaderTarget.Target35;
            var features = new HashSet<string>(StringComparer.Ordinal);
            var declarations = new List<string>();
            var targetFeatures = new HashSet<string>(StringComparer.Ordinal);
            foreach (var request in requests.OrderBy(item => item.Key, StringComparer.Ordinal))
            {
                var requirement = request.Value;
                if (requirement == null) continue;
                if (!Enum.IsDefined(typeof(FluxParticleShaderTarget), requirement.MinimumTarget))
                {
                    throw Error(passName, request.Key, "unsupported target " + requirement.MinimumTarget);
                }
                foreach (var feature in requirement.Features)
                {
                    if (feature == null || !_supported.Contains(feature))
                    {
                        throw Error(passName, request.Key, "unsupported require '" + feature +
                            "'. Geometry/tessellation stages and keyword-specific requirements are not generated.");
                    }
                    features.Add(feature);
                }
                if (requirement.MinimumTarget > target) target = requirement.MinimumTarget;
                targetFeatures.UnionWith(AdditionalTargetFeatures(requirement.MinimumTarget));
                declarations.Add(Safe(request.Key) + " | target=" + requirement.MinimumTarget +
                    " | require=" + string.Join(" ", requirement.Features));
            }
            // Unity targets are not a strict hierarchy: 4.6 lacks compute/randomwrite, and 5.0 lacks cubearray.
            targetFeatures.ExceptWith(AdditionalTargetFeatures(target));
            features.UnionWith(targetFeatures);
            return new FluxParticleShaderCompileSettings(passName, target, features, declarations);
        }

        static IEnumerable<string> AdditionalTargetFeatures(FluxParticleShaderTarget target)
        {
            // Geometry/tessellation are removed by Unity when their stages are absent in generated passes.
            switch (target)
            {
                case FluxParticleShaderTarget.Target45: return new[] { "compute", "randomwrite", "msaatex" };
                case FluxParticleShaderTarget.Target46: return new[] { "cubearray", "tesshw", "msaatex" };
                case FluxParticleShaderTarget.Target50: return new[] { "compute", "randomwrite", "msaatex", "tesshw" };
                default: return Array.Empty<string>();
            }
        }

        static InvalidOperationException Error(string passName, string source, string reason)
        {
            return new InvalidOperationException($"Shader requirements: Pass '{passName}', {source}: {reason}");
        }

        static string Safe(string value) => value.Replace('\r', ' ').Replace('\n', ' ');
    }
}
