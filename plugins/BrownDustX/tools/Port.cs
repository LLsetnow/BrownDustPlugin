
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using Mono.Cecil;
using Mono.Cecil.Cil;

static class Port {
    static Regex obfuscated = new Regex("[\\u1F00-\\u1FFF]{8,}", RegexOptions.Compiled);
    static bool Obf(string name) {return obfuscated.IsMatch(name);}
    static string Norm(string name) {return obfuscated.Replace(name, "#");}
    static string Scope(TypeReference t) {
        var n = t.GetElementType().Scope as AssemblyNameReference;
        return n == null ? "" : n.Name;
    }
    static string MShape(MethodReference m) {
        return (m.HasThis ? "i" : "s") + m.GenericParameters.Count + ":" + Norm(m.ReturnType.FullName) + "(" + string.Join(",", m.Parameters.Select(p => Norm(p.ParameterType.FullName))) + ")";
    }
    static string FShape(FieldReference f) {return Norm(f.FieldType.FullName);}
    static string Sig(MemberReference member) {
        var m=member as MethodReference; if (m != null) return "m:" + Norm(m.Name) + ":" + MShape(m);
        var f=member as FieldReference; if (f != null) return "f:" + Norm(f.Name) + ":" + FShape(f);
        return Norm(member.Name);
    }
    static string Kind(TypeDefinition t) {
        if (t.IsEnum) return "enum";
        if (t.IsInterface) return "interface";
        if (t.IsValueType) return "struct";
        return "class";
    }
    static string Base(TypeDefinition t) {
        return Kind(t) + "|" + (t.BaseType == null ? "" : Norm(t.BaseType.FullName)) + "|" + t.GenericParameters.Count + "|" +
            (t.DeclaringType == null ? "" : Norm(t.DeclaringType.FullName));
    }
    static Dictionary<string,int> Features(TypeDefinition t) {
        var result=new Dictionary<string,int>();
        foreach (var n in t.Methods.Cast<MemberReference>().Concat(t.Fields).Select(Sig)
               .Concat(t.Properties.Select(p=>"p:"+ Norm(p.Name)+":"+Norm(p.PropertyType.FullName)))
               .Concat(t.Interfaces.Select(i=>"i:"+Norm(i.InterfaceType.FullName)))
               .Concat(t.NestedTypes.Select(n=>"t:"+Norm(n.Name)+":"+Kind(n)))) {
            int count; result.TryGetValue(n,out count); result[n]=count+1;
        }
        return result;
    }
    static double Score(Dictionary<string,int> x, Dictionary<string,int> y) {
        int s=0, a=x.Values.Sum(), b=y.Values.Sum();
        if (a+b == 0) return 0;
        foreach(var kv in x) {int v;if(y.TryGetValue(kv.Key,out v))s+=Math.Min(kv.Value,v);}
        return 2.0*s/(a+b);
    }

    static readonly HashSet<string> OutOfScope = new HashSet<string> {
        "BrownDustX.HarmonyPatches.LobbyDecorationsLimit",
        "BrownDustX.HarmonyPatches.Minigame_SlapSlapPop",
        "BrownDustX.HarmonyPatches.NoToCensorship",
        "BrownDustX.HarmonyPatches.ContentVersions",
        "BrownDustX.HarmonyPatches.SlapSlapPopNetworkBypass"
    };
    const string OldGame = "2.41.13";
    const string NewGame = "2.42.10";
    const string LocalVersion = "2.42.10";
    static string ConvertVersion(string value) {
        return value.Replace(OldGame + ".1", LocalVersion).Replace(OldGame, NewGame);
    }
    static IEnumerable<MemberReference> Members(TypeDefinition t) {
        return t.Methods.Cast<MemberReference>().Concat(t.Fields);
    }
    static List<string> matcherLog=new List<string>();
    static string OpShape(Instruction i) {
        var m=i.Operand as MemberReference;
        if(m!=null) return i.OpCode.Code+":"+Norm(m.DeclaringType==null?m.FullName:m.DeclaringType.FullName)+":"+Sig(m);
        if(i.Operand is Instruction || i.Operand is Instruction[]) return i.OpCode.Code.ToString();
        return i.OpCode.Code+":"+(i.Operand==null?"":Norm(i.Operand.ToString()));
    }
    static string[] Body(MemberReference m) {
        var md=m as MethodDefinition;
        return md!=null && md.HasBody ? md.Body.Instructions.Select(OpShape).ToArray() : new string[0];
    }

    static IEnumerable<MethodDefinition> Within(TypeDefinition type) {
        foreach (var m in type.Methods.Where(m=>m.HasBody)) yield return m;
        foreach (var n in type.NestedTypes) foreach (var m in Within(n)) yield return m;
    }
    static FieldDefinition MatchFieldByUse(FieldDefinition oldField, TypeDefinition newType, IEnumerable<FieldDefinition> candidates) {
        var candidateSet=new HashSet<string>(candidates.Select(f=>f.FullName));
        var namedNew=Within(newType).Where(m=>!Obf(m.Name)).ToLookup(m=>m.Name+"|"+MShape(m));
        var scores=new Dictionary<string,int>();
        foreach(var older in Within((TypeDefinition)oldField.DeclaringType).Where(m=>!Obf(m.Name))) {
            var newer=namedNew[older.Name+"|"+MShape(older)].Where(m=>Norm(m.DeclaringType.FullName)==Norm(older.DeclaringType.FullName)).ToArray();
            if(newer.Length!=1) continue;
            var a=older.Body.Instructions; var b=newer[0].Body.Instructions;
            for(int i=0;i<a.Count;i++) {
                var f=a[i].Operand as FieldReference;
                if(f==null || f.FullName!=oldField.FullName) continue;
                for(int j=0;j<b.Count;j++) {
                    var g=b[j].Operand as FieldReference;
                    if(g==null || !candidateSet.Contains(g.FullName) || a[i].OpCode!=b[j].OpCode) continue;
                    int aligned=0;
                    for(int k=-3;k<=3;k++)
                        if(k!=0 && i+k>=0 && j+k>=0 && i+k<a.Count && j+k<b.Count && OpShape(a[i+k])==OpShape(b[j+k])) aligned++;
                    if(aligned<3) continue;
                    int s;scores.TryGetValue(g.FullName,out s);scores[g.FullName]=s+aligned+(i==j?2:0);
                }
            }
        }
        var best=scores.OrderByDescending(kv=>kv.Value).ToArray();
        if(best.Length==0 || best[0].Value<6 || (best.Length>1 && best[0].Value<best[1].Value+3)) return null;
        var match=candidates.Single(f=>f.FullName==best[0].Key);
        matcherLog.Add("field use\t"+oldField.FullName+"\t"+match.FullName+"\t"+string.Join(",",best.Select(x=>x.Value.ToString())));
        return match;
    }
    static MemberReference Match(MemberReference oldMember, TypeDefinition newType) {
        var members=Members(newType).ToArray();
        var sig=Sig(oldMember);
        var candidates=members.Where(m=>Sig(m)==sig).ToArray();
        if(oldMember.DeclaringType.Name=="SpineInteractionUI" && oldMember.Name=="ὮὣὯὨὬὬὫὩὦὥὨ")
            return candidates.Cast<MethodDefinition>().Single(m=>m.IsVirtual && m.HasBody &&
                m.Body.Instructions.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name=="SetInteractionIndex"));
        if(oldMember.DeclaringType.Name=="SpineInteractionHintController" &&
           oldMember.Name=="ὫὤὧὣὦὮὩὠὪὥὡ") {
            return candidates.Cast<MethodDefinition>().Single(m=>m.HasBody &&
                new[]{"IsSettedClick","IsSettedDrag","IsSettedLongPress"}.All(name=>
                m.Body.Instructions.Any(i=>i.Operand is MethodReference && ((MethodReference)i.Operand).Name==name)));
        }
        if(candidates.Length==1) return candidates[0];
        if(candidates.Length==0) throw new InvalidOperationException("Missing signature for "+oldMember.FullName+" in "+newType.FullName);
        if(oldMember is MethodDefinition) {
            var oldBody=Body(oldMember);
            var same=candidates.Where(m=>oldBody.SequenceEqual(Body(m))).ToArray();
            if(same.Length==1) return same[0];
            if(same.Length>1) candidates=same;
        }
        var f = oldMember as FieldDefinition;
        if(f!=null) { var resolved=MatchFieldByUse(f,newType,candidates.Cast<FieldDefinition>()); if(resolved!=null) return resolved; }
        var prior=Members((TypeDefinition)oldMember.DeclaringType).Where(m=>Sig(m)==sig).ToArray();
        var after=members.Where(m=>Sig(m)==sig).ToArray();
        if (prior.Length==after.Length) {
            var position=Array.IndexOf(prior,oldMember);
            if(position>=0 && candidates.Contains(after[position])) {
                matcherLog.Add("ordered"+'	'+oldMember.FullName+'	'+after[position].FullName);
                return after[position];
            }
        }
        throw new InvalidOperationException("Ambiguous "+oldMember.FullName+" in "+newType.FullName+" "+string.Join(" | ",candidates.Select(m=>m.FullName)));
    }
    static bool IsVersionAttribute(CustomAttribute a) {
        return a.AttributeType.FullName=="BepInEx.BepInPlugin" ||
               a.AttributeType.FullName=="System.Reflection.AssemblyFileVersionAttribute" ||
               a.AttributeType.FullName=="System.Reflection.AssemblyInformationalVersionAttribute";
    }
    static void EditVersion(CustomAttribute a) {
        if (!IsVersionAttribute(a)) return;
        for(int i=0;i<a.ConstructorArguments.Count;i++) {
            var p=a.ConstructorArguments[i];
            var s=p.Value as string;
            if(s==null || !s.Contains(OldGame)) continue;
            if(a.AttributeType.Name=="AssemblyInformationalVersionAttribute")
                s=LocalVersion+"+local.pc02";
            else s=ConvertVersion(s);
            a.ConstructorArguments[i]=new CustomAttributeArgument(p.Type,s);
        }
    }
    static bool Active(TypeDefinition t) {
        while(t!=null) {
            if(OutOfScope.Contains(t.FullName)) return false;
            t=t.DeclaringType;
        }
        return true;
    }
    static int Main(string[] args) {
        Console.OutputEncoding=new UTF8Encoding(false);
        try { Run(args); return 0; } catch(Exception e) { Console.Error.WriteLine(e.ToString()); return 1; }
    }

    static void AddDiagnostics(ModuleDefinition module, TypeDefinition main, TypeDefinition spine) {
        var baseType=main.BaseType.Resolve();
        var getter=module.ImportReference(baseType.Methods.Single(m=>m.Name=="get_Logger"));
        var source=baseType.Methods.Single(m=>m.Name=="get_Logger").ReturnType.Resolve();
        var logInfo=module.ImportReference(source.Methods.Single(m=>m.Name=="LogInfo"&&m.Parameters.Count==1&&m.Parameters[0].ParameterType.FullName=="System.Object"));
        var logError=module.ImportReference(source.Methods.Single(m=>m.Name=="LogError"&&m.Parameters.Count==1&&m.Parameters[0].ParameterType.FullName=="System.Object"));
        var instance=main.Fields.Single(f=>f.Name=="Instance");
        var report=new MethodDefinition("ReportPc02", Mono.Cecil.MethodAttributes.Assembly|Mono.Cecil.MethodAttributes.Static,module.TypeSystem.Void);
        report.Parameters.Add(new ParameterDefinition("message",Mono.Cecil.ParameterAttributes.None,module.TypeSystem.Object));
        report.Parameters.Add(new ParameterDefinition("error",Mono.Cecil.ParameterAttributes.None,module.TypeSystem.Boolean));
        main.Methods.Add(report);
        var gen=report.Body.GetILProcessor();
        var end=gen.Create(OpCodes.Ret);
        var success=gen.Create(OpCodes.Callvirt,logInfo);
        gen.Emit(OpCodes.Ldsfld,instance);
        gen.Emit(OpCodes.Brfalse,end);
        gen.Emit(OpCodes.Ldsfld,instance);
        gen.Emit(OpCodes.Call,getter);
        gen.Emit(OpCodes.Ldarg_0);
        gen.Emit(OpCodes.Ldarg_1);
        gen.Emit(OpCodes.Brfalse,success);
        gen.Emit(OpCodes.Callvirt,logError);
        gen.Emit(OpCodes.Br,end);
        gen.Append(success);
        gen.Append(end);
        var start=main.Methods.Single(m=>m.Name=="Start");
        var startPoint=start.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="StartGetModsCoroutine");
        Mark(start,startPoint,report,"Standalone PC 2.42.10: mod discovery started.");
        var startHandler=start.Body.ExceptionHandlers.Single(e=>e.HandlerType==ExceptionHandlerType.Catch);
        var ex=new VariableDefinition(startHandler.CatchType);
        start.Body.Variables.Add(ex);
        var startGen=start.Body.GetILProcessor();
        var first=startHandler.HandlerStart;
        if(first.OpCode!=OpCodes.Pop) throw new InvalidOperationException("Start catch shape");
        first.OpCode=OpCodes.Stloc;
        first.Operand=ex;
        AddAfter(startGen,first,new [] {startGen.Create(OpCodes.Ldarg_0),startGen.Create(OpCodes.Call,getter),startGen.Create(OpCodes.Ldloc,ex),startGen.Create(OpCodes.Callvirt,logError)});
        var patch=spine.Methods.Single(m=>m.Name=="Patch");
        var patchPoint=patch.Body.Instructions.Single(i=>i.Operand is MethodReference&&((MethodReference)i.Operand).Name=="PatchAll");
        Mark(patch,patchPoint,report,"Standalone PC 2.42.10: standing, special and dating Spine hooks installed.");
        var patchGen=patch.Body.GetILProcessor();
        foreach(var handler in patch.Body.ExceptionHandlers.Where(e=>e.HandlerType==ExceptionHandlerType.Catch)) {
            if(handler.HandlerStart.OpCode!=OpCodes.Pop) throw new InvalidOperationException("Spine catch shape");
            handler.HandlerStart.OpCode=OpCodes.Ldc_I4_1;
            AddAfter(patchGen,handler.HandlerStart,new [] {patchGen.Create(OpCodes.Call,report)});
        }
    }
    static void Mark(MethodDefinition method, Instruction point, MethodDefinition report,string message) {
        var gen=method.Body.GetILProcessor();
        AddAfter(gen,point,new [] {gen.Create(OpCodes.Ldstr,message),gen.Create(OpCodes.Ldc_I4_0),gen.Create(OpCodes.Call,report)});
    }
    static void AddAfter(ILProcessor gen, Instruction point, IEnumerable<Instruction> code) {
        foreach (var instruction in code) { gen.InsertAfter(point,instruction); point=instruction; }
    }

    static void RetargetHarmony(ModuleDefinition module, TypeDefinition[] types, Dictionary<string,TypeDefinition> oldTypes,
                                Dictionary<string,TypeDefinition> newTypes, Dictionary<string,string> typeMaps) {
        var allAttrs=types.SelectMany(t=>t.CustomAttributes.Concat(t.Methods.SelectMany(m=>m.CustomAttributes)));
        foreach (var attr in allAttrs.Where(a=>a.AttributeType.FullName=="HarmonyLib.HarmonyPatch")) {
            var position=-1;
            for(int i=0;i<attr.ConstructorArguments.Count;i++) {
                var s=attr.ConstructorArguments[i].Value as string;
                if(s!=null && Obf(s)) { position=i; break; }
            }
            if(position<0) continue;
            var oldName=(string)attr.ConstructorArguments[position].Value;
            var decl=attr.ConstructorArguments.Select(a=>a.Value).OfType<TypeReference>().Single();
            string newName;
            if(!typeMaps.TryGetValue(decl.FullName,out newName)) newName=decl.FullName;
            var original=oldTypes[decl.FullName];
            var current=newTypes[newName];
            var property=original.Properties.SingleOrDefault(x=>x.Name==oldName);
            string newSymbol;
            if(property!=null) {
                var newGetter=Match(property.GetMethod,current);
                newSymbol=current.Properties.Single(x=>x.GetMethod==newGetter).Name;
            } else {
                var oldMethod=original.Methods.Single(m=>m.Name==oldName);
                var newMethod=Match(oldMethod,current);
                newSymbol=newMethod.Name;
            }
            if (decl.FullName != current.FullName) {
                for (int i = 0; i < attr.ConstructorArguments.Count; i++) {
                    var typeArgument = attr.ConstructorArguments[i];
                    if (ReferenceEquals(typeArgument.Value, decl))
                        attr.ConstructorArguments[i] = new CustomAttributeArgument(typeArgument.Type, module.ImportReference(current));
                }
            }
            var argument=attr.ConstructorArguments[position];
            attr.ConstructorArguments[position]=new CustomAttributeArgument(argument.Type,newSymbol);
            Console.WriteLine("Harmony\t"+decl.FullName+"::"+oldName+"\t"+current.FullName+"::"+newSymbol);
        }
    }

    static void HideRetiredSetting(TypeDefinition conf) {
        var method=conf.Methods.Single(m=>m.Name=="GetConf");
        var il=method.Body.GetILProcessor();
        var instructions=method.Body.Instructions;
        var key=instructions.Single(i=>i.OpCode.Code==Code.Ldstr && (string)i.Operand=="REMOVE CENSORSHIP");
        var order=instructions.Skip(instructions.IndexOf(key)).First(i=>i.OpCode.Code==Code.Stfld &&
            ((FieldReference)i.Operand).DeclaringType.Name=="ConfigurationManagerAttributes" && ((FieldReference)i.Operand).Name=="Order");
        var sample=instructions.First(i=>i.OpCode.Code==Code.Stfld && ((FieldReference)i.Operand).DeclaringType.Name=="ConfigurationManagerAttributes" && ((FieldReference)i.Operand).Name=="Browsable" && i.Previous.OpCode.Code==Code.Newobj);
        AddAfter(il,order,new [] { il.Create(OpCodes.Dup),il.Create(OpCodes.Ldc_I4_0),il.Create(OpCodes.Newobj,(MethodReference)sample.Previous.Operand),il.Create(OpCodes.Stfld,(FieldReference)sample.Operand) });
    }
    static void Run(string[] args) {
        var r=new DefaultAssemblyResolver();
        r.AddSearchDirectory(Path.GetDirectoryName(args[1]));
        r.AddSearchDirectory(Path.GetDirectoryName(args[0]));
        r.AddSearchDirectory(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(args[1]),"..","..","BepInEx","core")));
        r.AddSearchDirectory(args[3]); r.AddSearchDirectory(Path.GetDirectoryName(args[2]));
        var p=ModuleDefinition.ReadModule(args[0],new ReaderParameters{AssemblyResolver=r});
        var old=ModuleDefinition.ReadModule(args[1]);
        var current=ModuleDefinition.ReadModule(args[2]);
        var oldTypes=old.GetTypes().ToDictionary(t=>t.FullName);
        var newTypes=current.GetTypes().ToDictionary(t=>t.FullName);
        var oldMembers=oldTypes.Values.SelectMany(Members).ToLookup(m=>m.Name);
        var typeMaps=new Dictionary<string,string>();
        var pTypes=p.GetTypes().Where(Active).ToArray();
        var pMethods=pTypes.SelectMany(t=>t.Methods).Where(m=>m.HasBody).ToArray();
        // Remove only reviewed, parameterless entry points for excluded features.
        foreach(var fn in pMethods) foreach(var inst in fn.Body.Instructions) {
            var method=inst.Operand as MethodReference;
            if(method==null || !OutOfScope.Contains(method.DeclaringType.FullName)) continue;
            if(inst.OpCode!=OpCodes.Call || method.HasThis || method.HasParameters || method.ReturnType.FullName!="System.Void" ||
                (method.Name!="Patch" && method.Name!="UpdateVoiceOptionsVisibility"))
                throw new InvalidOperationException("Unexpected reference to excluded code: "+fn.FullName+" "+method.FullName);
            inst.OpCode=OpCodes.Nop;
            inst.Operand=null;
        }
        var targets=p.GetTypeReferences().Concat(pTypes.SelectMany(t=>t.CustomAttributes.Concat(t.Methods.SelectMany(m=>m.CustomAttributes)))
            .Where(a=>a.AttributeType.FullName=="HarmonyLib.HarmonyPatch")
            .SelectMany(a=>a.ConstructorArguments).Select(a=>a.Value).OfType<TypeReference>());
        foreach(var name in targets.Where(t=>Scope(t)=="Assembly-CSharp" && Obf(t.FullName)).Select(t=>t.FullName).Distinct()){
            var src=oldTypes[name];
            var features=Features(src);
            var key=Base(src);
            var best=newTypes.Values.Where(t=>Obf(t.FullName)&&Base(t)==key)
                .Select(t=>new {t, score=Score(features,Features(t))}).OrderByDescending(x=>x.score).Take(2).ToArray();
            Console.WriteLine("type "+name+" "+string.Join(" ",best.Select(x=>x.t.FullName+"="+x.score)));
            if(best.Length==0 || best[0].score<0.75 || (best.Length>1 && best[0].score==best[1].score)) throw new Exception("Review "+name);
            typeMaps.Add(name,best[0].t.FullName);
        }
        var typeRewrites=new List<Tuple<TypeReference,TypeDefinition>>();
        foreach(var t in p.GetTypeReferences().Where(t=>Scope(t)=="Assembly-CSharp")) {
            string mapped;
            if(typeMaps.TryGetValue(t.FullName,out mapped)) typeRewrites.Add(Tuple.Create(t,newTypes[mapped]));
        }
        var literalRewrites=new List<Tuple<Instruction,string>>();
        foreach(var fn in pMethods) foreach(var inst in fn.Body.Instructions) {
            if (inst.OpCode.Code!=Code.Ldstr) continue;
            var value=(string)inst.Operand;
            if(value.Contains(OldGame)) {
                literalRewrites.Add(Tuple.Create(inst,ConvertVersion(value)));
                continue;
            }
            if(!Obf(value)) continue;
            var mode=fn.DeclaringType.Name;
            if (mode!="SpineReplacer" && mode!="LobbyDecorationsLimit" && mode!="DatingInteractions")
                throw new InvalidOperationException("Unknown reflection call site "+fn.FullName);
            var target=fn.Body.Instructions.Where(i=>i.OpCode.Code==Code.Ldtoken).Select(i=>i.Operand as TypeReference)
                .Where(t=>t!=null && Scope(t)=="Assembly-CSharp")
                .Select(t=>t.FullName).Distinct().ToArray();
            if (mode=="DatingInteractions") {
                if(fn.Name=="PatchPoints" || fn.Name=="StageChangeMoveNext")
                    target=new [] {"SpineInteractionActionController"};
                else if(fn.Name=="PatchGuards")
                    target=new [] {"SpineInteractionActionController","SpineInteractionRecordController","SpineInteractionUI"};
                else if(fn.Name=="EnsurePatched") target=new [] {"SpineInteractionUI"};
                else throw new InvalidOperationException("Unreviewed dating binding "+fn.FullName);
            }
            var names=oldMembers[value].Where(m=>target.Contains(m.DeclaringType.FullName)).Where(m=>mode!="SpineReplacer" || (m is MethodDefinition && ((MethodDefinition)m).ReturnType.FullName.Contains("AsyncOperationHandle") && ((MethodDefinition)m).Parameters.Any(x=>x.ParameterType.FullName=="System.Action`1<UnityEngine.GameObject>") && ((MethodDefinition)m).Parameters.Any(x=>x.ParameterType.FullName=="System.String"))).ToArray();
            if(names.Length!=1) throw new InvalidOperationException("Reflection name failed to resolve for "+fn.FullName+": "+value+" targets "+string.Join("|",target)+" options "+string.Join("|",oldMembers[value].Select(v=>v.FullName)));
            var before=names[0];
            var typeName=before.DeclaringType.FullName;
            string mapped;
            if(!typeMaps.TryGetValue(typeName,out mapped)) mapped=typeName;
            var match=Match(before,newTypes[mapped]);
            literalRewrites.Add(Tuple.Create(inst,match.Name));
            Console.WriteLine("reflection\t"+mode+"\t"+before.FullName+"\t"+match.FullName);
        }
        // 2.42.10 now returns a TrackEntry. The legacy idle call ignores it.
        foreach(var fn in pMethods) foreach(var inst in fn.Body.Instructions.ToArray()) {
            var call=inst.Operand as MethodReference;
            if(call==null || call.DeclaringType.FullName!="SpineAnimationObject" || call.Name!="SetSpineAnimationExternal") continue;
            if(fn.DeclaringType.Name!="DatingInteractions" || fn.Name!="PlayIdle" || call.ReturnType.FullName!="System.Void" ||
               (inst.OpCode!=OpCodes.Call && inst.OpCode!=OpCodes.Callvirt)) throw new InvalidOperationException(fn.FullName);
            var replacement=newTypes["SpineAnimationObject"].Methods.Single(m=>m.Name==call.Name && m.HasThis &&
                m.ReturnType.FullName=="Spine.TrackEntry" && m.Parameters.Select(x=>x.ParameterType.FullName)
                .SequenceEqual(call.Parameters.Select(x=>x.ParameterType.FullName)));
            var il=fn.Body.GetILProcessor();
            inst.Operand=p.ImportReference(replacement);
            il.InsertAfter(inst,il.Create(OpCodes.Pop));
            Console.WriteLine("adapted "+fn.FullName+" to "+replacement.FullName);
        }
        var seen=new HashSet<int>();
        var memberRewrites=new List<Tuple<MemberReference,string>>();
        int errors=0;
        foreach(var fn in pMethods) foreach(var inst in fn.Body.Instructions) {
            var item=inst.Operand as MemberReference;
            var generic=item as GenericInstanceMethod; if(generic!=null)item=generic.ElementMethod;
            if(item==null || item.MetadataToken.RID==0 || item is TypeReference || item.DeclaringType==null || Scope(item.DeclaringType)!="Assembly-CSharp" || !seen.Add(item.MetadataToken.ToInt32())) continue;
            var oldMember=(MemberReference)item.Resolve();
            if(oldMember==null) throw new InvalidOperationException("Could not resolve old reference "+item.FullName);
            var oldFull=oldMember.DeclaringType.FullName;
            string mapped;
            if(!typeMaps.TryGetValue(oldFull,out mapped)) mapped=oldFull;
            try {
                var match=Match(oldMember,newTypes[mapped]);
                if(match.Name!=item.Name) {
                    memberRewrites.Add(Tuple.Create(item,match.Name));
                    Console.WriteLine("member\t"+oldMember.FullName+"\t"+match.FullName+"\t"+fn.DeclaringType.Name+"::"+fn.Name);
                }
            } catch(Exception e) {
                errors++;
                Console.WriteLine("unresolved\t"+fn.FullName+"\t"+e.Message);
            }
        }
        RetargetHarmony(p,pTypes,oldTypes,newTypes,typeMaps);
        foreach(var log in matcherLog) Console.WriteLine(log);
        if(errors!=0) throw new InvalidOperationException("Unresolved direct references "+errors);
        foreach(var change in typeRewrites) change.Item1.Name=change.Item2.Name;
        foreach(var change in memberRewrites) change.Item1.Name=change.Item2;
        foreach(var change in literalRewrites) change.Item1.Operand=change.Item2;
        var main=pTypes.Single(t=>t.FullName=="BrownDustX.BrownDustX");
        foreach(var type in p.Types.Where(t=>OutOfScope.Contains(t.FullName)).ToArray()) p.Types.Remove(type);
        foreach(var attribute in p.Assembly.CustomAttributes.Concat(pTypes.SelectMany(t=>t.CustomAttributes))) EditVersion(attribute);
        foreach(var field in pTypes.SelectMany(t=>t.Fields)) {
            var s=field.HasConstant?field.Constant as string:null;
            if(s!=null && s.Contains(OldGame)) field.Constant=ConvertVersion(s);
        }
        // The integrated build already has its own startup and patch error handling.
        if (!pTypes.Any(t=>t.Name=="DatingInteractions") && !main.Methods.Any(m=>m.Name=="ReportPc02")) {
            AddDiagnostics(p,main,pTypes.Single(t=>t.FullName=="BrownDustX.HarmonyPatches.SpineReplacer"));
            HideRetiredSetting(pTypes.Single(t=>t.FullName=="BrownDustX.Conf"));
        }
        p.Assembly.Name.Version=new Version(LocalVersion.Split('.').Length==3 ? LocalVersion+".0" : LocalVersion);
        p.Mvid=Guid.NewGuid();
        p.Write(args[4]);
        Console.WriteLine("wrote "+typeRewrites.Count+" type refs, "+memberRewrites.Count+" member names, "+literalRewrites.Count+" literals");
    }
}
