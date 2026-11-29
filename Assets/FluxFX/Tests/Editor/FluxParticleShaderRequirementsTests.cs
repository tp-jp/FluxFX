using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TpLab.Flux.FX.Editor.Build;
using TpLab.Flux.FX.Editor.Compilation.Compiler;
using TpLab.Flux.FX.Editor.Compilation.Definitions;
using TpLab.Flux.FX.Editor.Compilation.ShaderGeneration;
using TpLab.Flux.FX.Editor.Core;
using TpLab.Flux.FX.Editor.Contracts;
using TpLab.Flux.FX.Editor.Modules;
using TpLab.Flux.FX.Editor.Modules.Shared;
using TpLab.Flux.FX.Scripts.Modules;
using TpLab.Flux.FX.Udon;
using UnityEditor;
using UnityEngine;

namespace TpLab.Flux.FX.Tests.Editor
{
    public sealed class FluxParticleShaderRequirementsTests
    {
        [Test]
        public void NoRequirementsKeepAllPassesAt35()
        {
            var program = Generate(Create());
            Assert.IsTrue(program.Passes.All(pass => pass.CompileSettings.Target == FluxParticleShaderTarget.Target35));
            foreach (var source in program.Passes.Select(pass => pass.Source).Concat(program.ClearSources)
                .Concat(new[] { program.AvailabilitySource, FluxParticleRenderShaderGenerator.Generate(program),
                    FluxParticleTrailShaderGenerator.Generate(program) }))
            {
                StringAssert.Contains("#pragma target 3.5", source);
                StringAssert.DoesNotContain("#pragma require", source);
                StringAssert.DoesNotContain("// FluxFX requirements:", source);
            }
        }

        [Test]
        public void UpdateRequirementsOnlyAffectPassThatExecutesOperation()
        {
            var definitions = Create();
            Require(definitions, "gravity", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50));
            // The pipeline clones Operation definitions; it must preserve the declaration.
            FluxParticleValuePipelineResolver.Resolve(definitions, "particle.velocity", definitions.OptionalDependencies);
            var program = Generate(definitions);
            Assert.AreEqual(FluxParticleShaderTarget.Target50, Velocity(program).CompileSettings.Target);
            Assert.IsTrue(program.Passes.Where(pass => pass != Velocity(program))
                .All(pass => pass.CompileSettings.Target == FluxParticleShaderTarget.Target35));
            Assert.AreEqual(FluxParticleShaderTarget.Target35, program.RenderCompileSettings.Target);
            Assert.AreEqual(FluxParticleShaderTarget.Target35, program.AvailabilityCompileSettings.Target);
            Assert.IsTrue(program.ClearSources.All(source => source.Contains("#pragma target 3.5")));
        }

        [TestCase(FluxParticleShaderTarget.Target45, FluxParticleShaderTarget.Target46, "compute", "randomwrite")]
        [TestCase(FluxParticleShaderTarget.Target46, FluxParticleShaderTarget.Target50, "cubearray", "cubearray")]
        public void NonHierarchicalTargetsRetainAllFeatures(FluxParticleShaderTarget first,
            FluxParticleShaderTarget second, string featureA, string featureB)
        {
            var definitions = Create();
            Require(definitions, "gravity", new FluxParticleShaderRequirements(first, new[] { "integers", "msaatex" }));
            Require(definitions, "drag", new FluxParticleShaderRequirements(second, new[] { "msaatex" }));
            var settings = Velocity(Generate(definitions)).CompileSettings;
            Assert.AreEqual(second, settings.Target);
            CollectionAssert.Contains(settings.Features, featureA);
            CollectionAssert.Contains(settings.Features, featureB);
            Assert.AreEqual(1, settings.Features.Count(feature => feature == "msaatex"));
        }

        [Test]
        public void RenderRequirementsReachBillboardMeshAndTrailCaptureOnly()
        {
            var definitions = Create();
            Require(definitions, "render.color", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50));
            var program = Generate(definitions);
            foreach (var source in new[] { FluxParticleRenderShaderGenerator.Generate(program),
                FluxParticleRenderShaderGenerator.Generate(program, FluxParticleRenderMode.Mesh),
                FluxParticleTrailShaderGenerator.Generate(program) })
            {
                StringAssert.Contains("#pragma target 5.0", source);
                StringAssert.Contains("Operation render.color", source);
            }
            Assert.IsTrue(program.Passes.All(pass => pass.CompileSettings.Target == FluxParticleShaderTarget.Target35));
            Assert.AreEqual(FluxParticleShaderTarget.Target35, program.AvailabilityCompileSettings.Target);
        }

        [Test]
        public void RecursiveProviderRequirementsAreScopedToConsumers()
        {
            var definitions = Create();
            AddProvider(definitions, "test.leaf", null, new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50));
            AddProvider(definitions, "test.parent", "test.leaf", null);
            AddProvider(definitions, "test.unused", null, new FluxParticleShaderRequirements(features: new[] { "not-supported" }));
            var op = definitions.Operations["gravity"];
            definitions.ReplaceOperation(Copy(op, op.ShaderRequirements,
                op.Reads.Concat(new[] { new FluxParticleValueRead("test.parent", FluxParticleReadVersion.Provided) })));
            var program = Generate(definitions);
            Assert.AreEqual(FluxParticleShaderTarget.Target50, Velocity(program).CompileSettings.Target);
            StringAssert.Contains("Provider test.leaf", Velocity(program).Source);
            StringAssert.DoesNotContain("test.unused", Velocity(program).Source);
            Assert.AreEqual(FluxParticleShaderTarget.Target35, program.RenderCompileSettings.Target);
        }

        [Test]
        public void LifecycleProviderRequirementsReachAvailabilityRenderAndSimulationButNotClear()
        {
            var source = Create();
            var definitions = new FluxParticleDefinitionBuilder();
            foreach (var value in source.Values.Values) definitions.AddValue(value);
            foreach (var parameter in source.Parameters.Values) definitions.AddParameter(parameter);
            foreach (var op in source.Operations.Values) definitions.AddOperation(op);
            foreach (var provider in source.Providers.Values)
            {
                definitions.AddProvider(provider.ValueId != "particle.lifetime" ? provider :
                    new FluxParticleValueProvider(provider.ValueId, provider.Kind, provider.Inputs, provider.Parameters,
                        provider.HlslPath, provider.EntryPoint,
                        shaderRequirements: new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50)));
            }
            var program = Generate(definitions);
            Assert.AreEqual(FluxParticleShaderTarget.Target50, program.AvailabilityCompileSettings.Target);
            Assert.AreEqual(FluxParticleShaderTarget.Target50, program.RenderCompileSettings.Target);
            Assert.IsTrue(program.Passes.All(pass => pass.CompileSettings.Target == FluxParticleShaderTarget.Target50));
            Assert.IsTrue(program.ClearSources.All(shader => shader.Contains("#pragma target 3.5")));
        }

        [TestCase("geometry")]
        [TestCase("tessellation")]
        [TestCase("not-supported")]
        [TestCase("integers : SOME_KEYWORD")]
        [TestCase("integers\n#pragma target 5.0")]
        public void InvalidRequirementsReportPassModuleAndOperation(string feature)
        {
            var definitions = Create();
            Require(definitions, "gravity", new FluxParticleShaderRequirements(features: new[] { feature }));
            var error = Assert.Throws<InvalidOperationException>(() => Generate(definitions));
            StringAssert.Contains("Pass 'Step", error.Message);
            StringAssert.Contains("Module fluxfx.gravity/Operation gravity", error.Message);
        }

        [Test]
        public void UnknownTargetReportsSource()
        {
            var definitions = Create();
            Require(definitions, "gravity", new FluxParticleShaderRequirements((FluxParticleShaderTarget)60));
            StringAssert.Contains("Operation gravity", Assert.Throws<InvalidOperationException>(() => Generate(definitions)).Message);
        }

        [Test]
        public void PublicModuleBuilderKeepsRequirementsEvenWhenInitiallyDisabled()
        {
            var definitions = Create();
            var contract = new FluxParticleModuleContractBuilder("test.requirements").Handle("TestRequirementsHandle")
                .Accessor("TestRequirements").Enabled("test.requirements.enabled").Build();
            var contribution = new FluxParticleModuleContribution(new FluxParticleProgramContribution(definitions), contract, false);
            contribution.Operation("test.requirements", FluxParticlePhase.Update,
                new[] { new FluxParticleValueRead("particle.velocity", FluxParticleReadVersion.AfterOperation, "drag") },
                new[] { new FluxParticleValueWrite("particle.velocity", FluxParticleWriteKind.Modify) },
                "Assets/RequirementsTest.hlsl", "TestRequirements", true,
                shaderRequirements: new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50, new[] { "integers" }));
            contribution.Complete();
            definitions.ReplaceOperation(FluxParticleValuePipelineResolver.Connect(definitions.Operations["motion"],
                "particle.velocity", "test.requirements"));
            var program = Generate(definitions);
            Assert.AreEqual(FluxParticleShaderTarget.Target50, Velocity(program).CompileSettings.Target);
            StringAssert.Contains("Module test.requirements/Operation test.requirements", Velocity(program).Source);
        }

        [Test]
        public void ProjectedSpawnKeepsRequirementsOnEveryDestinationPass()
        {
            var definitions = Create();
            definitions.AddValue(new FluxParticleValueDefinition("test.spawn-extra", FluxParticleValueType.Float,
                FluxParticleWritePolicy.SharedMutable, "fluxfx.core"));
            var op = definitions.Operations["spawn.velocity"];
            var requirement = new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50);
            definitions.ReplaceOperation(new FluxParticleOperationDefinition(op.Id, op.OwnerId, op.Phase, op.Reads,
                op.Writes.Concat(new[] { new FluxParticleValueWrite("test.spawn-extra", FluxParticleWriteKind.Initialize) }),
                op.Dependencies, op.HlslPath, op.EntryPoint, op.Parameters, shaderRequirements: requirement));
            var program = Generate(definitions);
            var passes = program.Passes.Where(pass => pass.Plan.SpawnOperations.Any(operation => operation.Id == op.Id)).ToArray();
            Assert.Greater(passes.Length, 1);
            foreach (var pass in passes)
            {
                Assert.AreEqual(FluxParticleShaderTarget.Target50, pass.CompileSettings.Target);
                Assert.AreSame(requirement, pass.Plan.SpawnOperations.Single(operation => operation.Id == op.Id).ShaderRequirements);
            }
        }

        [Test]
        public void DeclarationOrderIsCanonicalAndInputCannotMutateRequirements()
        {
            var features = new List<string> { "msaatex", "integers", "integers" };
            var requirement = new FluxParticleShaderRequirements(features: features);
            features.Clear();
            var a = Create();
            Require(a, "gravity", requirement);
            var b = Create();
            Require(b, "gravity", new FluxParticleShaderRequirements(features: new[] { "integers", "msaatex" }));
            Assert.AreEqual(Velocity(Generate(a)).Source, Velocity(Generate(b)).Source);
            CollectionAssert.AreEqual(new[] { "integers", "msaatex" }, requirement.Features);
        }

        [Test]
        public void DeclarationChangeInvalidatesSourceEvenWhenResolvedTargetDoesNotChange()
        {
            var definitions = Create();
            Require(definitions, "gravity", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50));
            var before = Velocity(Generate(definitions)).Source;
            Require(definitions, "drag", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target35));
            var after = Velocity(Generate(definitions));
            Assert.AreEqual(FluxParticleShaderTarget.Target50, after.CompileSettings.Target);
            Assert.AreNotEqual(before, after.Source);
        }

        [Test]
        public void PublicStoreCompilesReusesAndSeparatesRequirementChanges()
        {
            var root = FluxParticleTestPaths.TemporaryRoot + "/Requirements_" + Guid.NewGuid().ToString("N");
            FluxParticleGenerationSession session = null;
            try
            {
                session = FluxParticleGenerationSession.Begin("RequirementsTest", root);
                var definitions = Create();
                var baseline = FluxParticleShaderStore.Save(Velocity(Generate(definitions)).Source, session, "baseline");
                Require(definitions, "gravity", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50,
                    new[] { "integers" }));
                var program = Generate(definitions);
                var shader = FluxParticleShaderStore.Save(Velocity(program).Source, session, "module-a");
                Assert.AreNotEqual(AssetDatabase.GetAssetPath(baseline), AssetDatabase.GetAssetPath(shader));
                Assert.AreSame(shader, FluxParticleShaderStore.Save(Velocity(program).Source, session, "module-b"));
                Require(definitions, "render.color", new FluxParticleShaderRequirements(FluxParticleShaderTarget.Target50));
                program = Generate(definitions);
                FluxParticleShaderStore.Save(FluxParticleRenderShaderGenerator.Generate(program), session, "billboard");
                FluxParticleShaderStore.Save(FluxParticleRenderShaderGenerator.Generate(program, FluxParticleRenderMode.Mesh), session, "mesh");
                FluxParticleShaderStore.Save(FluxParticleTrailShaderGenerator.Generate(program), session, "trail");
                Assert.IsFalse(ShaderUtil.ShaderHasError(baseline));
                Assert.IsFalse(ShaderUtil.ShaderHasError(shader));
            }
            finally
            {
                session?.Dispose();
                AssetDatabase.DeleteAsset(root);
                FluxParticleTestPaths.RemoveEmptyGenerationLedger(root);
                if (session != null) File.Delete(session.ManifestPath);
            }
        }

        static FluxParticleDefinitionBuilder Create()
        {
            var definitions = FluxParticleCoreDefinitions.Create();
            definitions.AddProvider(new FluxParticleValueProvider("particle.start-size", FluxParticleProviderKind.Uniform));
            definitions.AddOperation(new FluxParticleOperationDefinition("render.size-start", "fluxfx.core", FluxParticlePhase.Render,
                new[] { new FluxParticleValueRead("particle.start-size", FluxParticleReadVersion.Provided) },
                new[] { new FluxParticleValueWrite("render.size", FluxParticleWriteKind.Replace) }, null,
                "Packages/com.tplab.flux.fx/Editor/Core/Hlsl/RenderStartSize.hlsl", "FluxFX_RenderStartSize"));
            new FluxParticleModuleRegistry().Contribute(new FluxParticleModule[]
            {
                new FluxParticleGravityModule(), new FluxParticleDragModule(), new FluxParticleColorOverLifetimeModule()
            }, new FluxParticleProgramContribution(definitions));
            FluxParticleVelocityPipelineResolver.Resolve(definitions);
            return definitions;
        }

        static FluxParticleShaderProgram Generate(FluxParticleDefinitionBuilder definitions)
        {
            return new FluxParticleProgramShaderGenerator().Generate(new FluxParticleProgramCompiler().Compile(definitions),
                "Hidden/FluxFX/RequirementsTests", FluxParticleCoreDefinitions.CreateLifecycle());
        }

        static FluxParticleGeneratedPass Velocity(FluxParticleShaderProgram program)
        {
            return program.Passes.Single(pass => pass.Plan.UpdateOperations.Any(op => op.Id == "gravity"));
        }

        static void Require(FluxParticleDefinitionBuilder definitions, string id, FluxParticleShaderRequirements requirement)
        {
            definitions.ReplaceOperation(Copy(definitions.Operations[id], requirement));
        }

        static FluxParticleOperationDefinition Copy(FluxParticleOperationDefinition op, FluxParticleShaderRequirements requirement,
            IEnumerable<FluxParticleValueRead> reads = null)
        {
            return new FluxParticleOperationDefinition(op.Id, op.OwnerId, op.Phase, reads ?? op.Reads, op.Writes,
                op.Dependencies, op.HlslPath, op.EntryPoint, op.Parameters, op.EnabledParameterId, op.UseValueArguments, requirement);
        }

        static void AddProvider(FluxParticleDefinitionBuilder definitions, string id, string input, FluxParticleShaderRequirements requirement)
        {
            definitions.AddValue(new FluxParticleValueDefinition(id, FluxParticleValueType.Float, FluxParticleWritePolicy.ReadOnly, "test"));
            definitions.AddProvider(new FluxParticleValueProvider(id, FluxParticleProviderKind.Derived,
                input == null ? null : new[] { input }, hlslPath: "Assets/RequirementsTest.hlsl", entryPoint: "Evaluate",
                shaderRequirements: requirement));
        }
    }
}
