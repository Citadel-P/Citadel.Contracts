using System.Globalization;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace Hosting.DockerClient.ComposeParser;

public static class ComposeYaml
{
    public static readonly IDeserializer Deserializer =
        new StaticDeserializerBuilder(new StaticYamlContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .IgnoreUnmatchedProperties()
            .WithTypeConverter(new StringOrListConverter())
            .WithTypeConverter(new EnvVarsConverter())
            .WithTypeConverter(new PortsConverter())
            .WithTypeConverter(new VolumesConverter())
            .WithTypeConverter(new DependsOnConverter())
            .WithTypeConverter(new ServiceNetworksConverter())
            .WithTypeConverter(new SecretRefsConverter())
            .WithTypeConverter(new ConfigRefsConverter())
            .WithTypeConverter(new ExternalRefConverter())
            .WithTypeConverter(new UlimitsConverter())
            .Build();

    public static readonly ISerializer Serializer =
        new StaticSerializerBuilder(new StaticYamlContext())
            .WithNamingConvention(UnderscoredNamingConvention.Instance)
            .WithTypeConverter(new StringOrListConverter())
            .WithTypeConverter(new EnvVarsConverter())
            .WithTypeConverter(new PortsConverter())
            .WithTypeConverter(new VolumesConverter())
            .WithTypeConverter(new DependsOnConverter())
            .WithTypeConverter(new ServiceNetworksConverter())
            .WithTypeConverter(new SecretRefsConverter())
            .WithTypeConverter(new ConfigRefsConverter())
            .WithTypeConverter(new ExternalRefConverter())
            .WithTypeConverter(new UlimitsConverter())
            .ConfigureDefaultValuesHandling(DefaultValuesHandling.OmitNull)
            .Build();
}

// ---------- parser utility ----------
static class ParserUtil
{
    // Skip the current node and all nested nodes.
    public static void SkipNode(this IParser parser)
    {
        if (parser.Accept<Scalar>(out _))
        {
            parser.Consume<Scalar>();
            return;
        }
        if (parser.Accept<SequenceStart>(out _))
        {
            parser.Consume<SequenceStart>();
            int depth = 1;
            while (depth > 0)
            {
                if (parser.Accept<SequenceStart>(out _)) { parser.Consume<SequenceStart>(); depth++; }
                else if (parser.Accept<MappingStart>(out _)) { parser.Consume<MappingStart>(); depth++; }
                else if (parser.Accept<SequenceEnd>(out _)) { parser.Consume<SequenceEnd>(); depth--; }
                else if (parser.Accept<MappingEnd>(out _)) { parser.Consume<MappingEnd>(); depth--; }
                else parser.Consume<ParsingEvent>();
            }
            return;
        }
        if (parser.Accept<MappingStart>(out _))
        {
            parser.Consume<MappingStart>();
            int depth = 1;
            while (depth > 0)
            {
                if (parser.Accept<SequenceStart>(out _)) { parser.Consume<SequenceStart>(); depth++; }
                else if (parser.Accept<MappingStart>(out _)) { parser.Consume<MappingStart>(); depth++; }
                else if (parser.Accept<SequenceEnd>(out _)) { parser.Consume<SequenceEnd>(); depth--; }
                else if (parser.Accept<MappingEnd>(out _)) { parser.Consume<MappingEnd>(); depth--; }
                else parser.Consume<ParsingEvent>();
            }
            return;
        }
        if (parser.Accept<ParsingEvent>(out _)) parser.Consume<ParsingEvent>();
    }
}

// ---------- converters (new signatures) ----------

sealed class StringOrListConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(StringOrList);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var list = new StringOrList();

        if (parser.Accept<Scalar>(out _))
        {
            list.Add(parser.Consume<Scalar>().Value ?? string.Empty);
            return list;
        }

        if (parser.Accept<SequenceStart>(out _))
        {
            parser.Consume<SequenceStart>();
            while (!parser.Accept<SequenceEnd>(out _))
                list.Add(parser.Consume<Scalar>().Value ?? string.Empty);
            parser.Consume<SequenceEnd>();
            return list;
        }

        throw new YamlException("Expected string or sequence for StringOrList");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var list = value as IEnumerable<string> ?? Array.Empty<string>();
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (var s in list) emitter.Emit(new Scalar(s ?? string.Empty));
        emitter.Emit(new SequenceEnd());
    }
}

sealed class EnvVarsConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(EnvVars);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var dict = new EnvVars();

        if (parser.Accept<MappingStart>(out _))
        {
            parser.Consume<MappingStart>();
            while (!parser.Accept<MappingEnd>(out _))
            {
                var key = parser.Consume<Scalar>().Value ?? "";
                var val = parser.Accept<Scalar>(out _) ? parser.Consume<Scalar>().Value ?? "" : "";
                dict[key] = val;
            }
            parser.Consume<MappingEnd>();
            return dict;
        }

        if (parser.Accept<SequenceStart>(out _))
        {
            parser.Consume<SequenceStart>();
            while (!parser.Accept<SequenceEnd>(out _))
            {
                var pair = parser.Consume<Scalar>().Value ?? "";
                var idx = pair.IndexOf('=');
                if (idx >= 0) dict[pair[..idx]] = pair[(idx + 1)..];
                else dict[pair] = "";
            }
            parser.Consume<SequenceEnd>();
            return dict;
        }

        throw new YamlException("environment must be mapping or sequence");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var dict = value as IDictionary<string, string> ?? new Dictionary<string, string>();
        emitter.Emit(new MappingStart());
        foreach (var kv in dict) { emitter.Emit(new Scalar(kv.Key)); emitter.Emit(new Scalar(kv.Value ?? "")); }
        emitter.Emit(new MappingEnd());
    }
}

sealed class PortsConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(PortsOrMappings) || type == typeof(List<PortMapping>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var list = new PortsOrMappings();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            if (parser.Accept<Scalar>(out _))
            {
                list.Add(ParseShortPort(parser.Consume<Scalar>().Value));
            }
            else if (parser.Accept<MappingStart>(out _))
            {
                var pm = new PortMapping { Protocol = "tcp" };
                parser.Consume<MappingStart>();
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var k = parser.Consume<Scalar>().Value ?? "";
                    var v = parser.Accept<Scalar>(out _) ? parser.Consume<Scalar>().Value : null;
                    switch (k)
                    {
                        case "target": pm.Target = v; break;
                        case "published": pm.Published = v; break;
                        case "protocol": pm.Protocol = v; break;
                        case "mode": pm.Mode = v; break;
                        case "host_ip": pm.HostIp = v; break;
                        default: parser.SkipNode(); break;
                    }
                }
                parser.Consume<MappingEnd>();
                list.Add(pm);
            }
            else
            {
                parser.SkipNode();
            }
        }
        parser.Consume<SequenceEnd>();
        return list;
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var list = value as IEnumerable<PortMapping> ?? Array.Empty<PortMapping>();
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (var p in list)
        {
            if (!string.IsNullOrEmpty(p.Raw)) { emitter.Emit(new Scalar(p.Raw)); continue; }
            emitter.Emit(new MappingStart());
            if (p.Target != null) emitter.EmitKV("target", p.Target);
            if (p.Published != null) emitter.EmitKV("published", p.Published);
            if (p.Protocol != null) emitter.EmitKV("protocol", p.Protocol);
            if (p.Mode != null) emitter.EmitKV("mode", p.Mode);
            if (p.HostIp != null) emitter.EmitKV("host_ip", p.HostIp);
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new SequenceEnd());
    }

    static PortMapping ParseShortPort(string? raw)
    {
        var pm = new PortMapping { Raw = raw, Protocol = "tcp" };
        if (string.IsNullOrWhiteSpace(raw)) return pm;

        var s = raw!;
        var protoSplit = s.Split('/', 2);
        if (protoSplit.Length == 2) { s = protoSplit[0]; pm.Protocol = protoSplit[1]; }

        string? hostIp = null;
        var ipSplit = s.Split(':');
        if (ipSplit.Length == 3) { hostIp = ipSplit[0]; pm.Published = ipSplit[1]; pm.Target = ipSplit[2]; }
        else if (ipSplit.Length == 2) { pm.Published = ipSplit[0]; pm.Target = ipSplit[1]; }
        else { pm.Target = ipSplit[0]; }

        pm.HostIp = hostIp;
        return pm;
    }
}

sealed class VolumesConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(VolumesOrMounts) || type == typeof(List<VolumeMount>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var list = new VolumesOrMounts();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            if (parser.Accept<Scalar>(out _))
            {
                list.Add(ParseShortVolume(parser.Consume<Scalar>().Value));
            }
            else if (parser.Accept<MappingStart>(out _))
            {
                var vm = new VolumeMount();
                parser.Consume<MappingStart>();
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var key = parser.Consume<Scalar>().Value ?? "";
                    switch (key)
                    {
                        case "type": vm.Type = parser.Consume<Scalar>().Value; break;
                        case "source": vm.Source = parser.Consume<Scalar>().Value; break;
                        case "target": vm.Target = parser.Consume<Scalar>().Value; break;
                        case "read_only":
                            {
                                var val = parser.Consume<Scalar>().Value;
                                vm.ReadOnly = bool.TryParse(val, out var b) ? b : null;
                                break;
                            }
                        case "consistency": vm.Consistency = parser.Consume<Scalar>().Value; break;
                        case "bind":
                            vm.Bind ??= new BindOptions();
                            parser.Consume<MappingStart>();
                            while (!parser.Accept<MappingEnd>(out _))
                            {
                                var bk = parser.Consume<Scalar>().Value ?? "";
                                var bv = parser.Consume<Scalar>().Value;
                                if (bk == "propagation") vm.Bind.Propagation = bv;
                                else if (bk == "selinux") vm.Bind.Selinux = bool.TryParse(bv, out var sb) ? sb : null;
                                else parser.SkipNode();
                            }
                            parser.Consume<MappingEnd>();
                            break;
                        default:
                            parser.SkipNode();
                            break;
                    }
                }
                parser.Consume<MappingEnd>();
                list.Add(vm);
            }
            else parser.SkipNode();
        }
        parser.Consume<SequenceEnd>();
        return list;
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var list = value as IEnumerable<VolumeMount> ?? Array.Empty<VolumeMount>();
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (var v in list)
        {
            if (!string.IsNullOrEmpty(v.Raw)) { emitter.Emit(new Scalar(v.Raw)); continue; }
            emitter.Emit(new MappingStart());
            if (v.Type != null) emitter.EmitKV("type", v.Type);
            if (v.Source != null) emitter.EmitKV("source", v.Source);
            if (v.Target != null) emitter.EmitKV("target", v.Target);
            if (v.ReadOnly.HasValue) emitter.EmitKV("read_only", v.ReadOnly.Value ? "true" : "false");
            if (v.Consistency != null) emitter.EmitKV("consistency", v.Consistency);
            if (v.Bind is { } b)
            {
                emitter.Emit(new Scalar("bind"));
                emitter.Emit(new MappingStart());
                if (b.Propagation != null) emitter.EmitKV("propagation", b.Propagation);
                if (b.Selinux.HasValue) emitter.EmitKV("selinux", b.Selinux.Value ? "true" : "false");
                emitter.Emit(new MappingEnd());
            }
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new SequenceEnd());
    }

    static VolumeMount ParseShortVolume(string? raw)
    {
        var vm = new VolumeMount { Raw = raw };
        if (string.IsNullOrWhiteSpace(raw)) return vm;

        var parts = raw!.Split(':');
        if (parts.Length >= 2) { vm.Source = parts[0]; vm.Target = parts[1]; }
        if (parts.Length >= 3) { vm.ReadOnly = parts[2].IndexOf("ro", StringComparison.OrdinalIgnoreCase) >= 0; }
        return vm;
    }
}

sealed class DependsOnConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(DependsOnMap) || type == typeof(Dictionary<string, DependsOnCondition>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var map = new DependsOnMap();

        if (parser.Accept<SequenceStart>(out _))
        {
            parser.Consume<SequenceStart>();
            while (!parser.Accept<SequenceEnd>(out _))
            {
                var svc = parser.Consume<Scalar>().Value ?? "";
                map[svc] = new DependsOnCondition { Condition = "service_started" };
            }
            parser.Consume<SequenceEnd>();
            return map;
        }

        if (parser.Accept<MappingStart>(out _))
        {
            parser.Consume<MappingStart>();
            while (!parser.Accept<MappingEnd>(out _))
            {
                var svc = parser.Consume<Scalar>().Value ?? "";
                if (parser.Accept<MappingStart>(out _))
                {
                    var cond = new DependsOnCondition { Condition = "service_started" };
                    parser.Consume<MappingStart>();
                    while (!parser.Accept<MappingEnd>(out _))
                    {
                        var k = parser.Consume<Scalar>().Value ?? "";
                        var v = parser.Consume<Scalar>().Value;
                        if (k == "condition") cond.Condition = v;
                        else parser.SkipNode();
                    }
                    parser.Consume<MappingEnd>();
                    map[svc] = cond;
                }
                else
                {
                    map[svc] = new DependsOnCondition { Condition = "service_started" };
                }
            }
            parser.Consume<MappingEnd>();
            return map;
        }

        throw new YamlException("depends_on must be list or mapping");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var dict = value as IDictionary<string, DependsOnCondition> ?? new Dictionary<string, DependsOnCondition>();
        emitter.Emit(new MappingStart());
        foreach (var kv in dict)
        {
            emitter.Emit(new Scalar(kv.Key));
            emitter.Emit(new MappingStart());
            if (!string.IsNullOrEmpty(kv.Value?.Condition))
                emitter.EmitKV("condition", kv.Value!.Condition!);
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new MappingEnd());
    }
}

sealed class ServiceNetworksConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(ServiceNetworks) || type == typeof(Dictionary<string, ServiceNetworkConfig>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var map = new ServiceNetworks();

        if (parser.Accept<SequenceStart>(out _))
        {
            parser.Consume<SequenceStart>();
            while (!parser.Accept<SequenceEnd>(out _))
            {
                map[parser.Consume<Scalar>().Value ?? ""] = new ServiceNetworkConfig();
            }
            parser.Consume<SequenceEnd>();
            return map;
        }

        if (parser.Accept<MappingStart>(out _))
        {
            parser.Consume<MappingStart>();
            while (!parser.Accept<MappingEnd>(out _))
            {
                var name = parser.Consume<Scalar>().Value ?? "";
                if (parser.Accept<MappingStart>(out _))
                {
                    var cfg = new ServiceNetworkConfig();
                    parser.Consume<MappingStart>();
                    while (!parser.Accept<MappingEnd>(out _))
                    {
                        var k = parser.Consume<Scalar>().Value ?? "";
                        if (k == "aliases" && parser.Accept<SequenceStart>(out _))
                        {
                            cfg.Aliases = new List<string>();
                            parser.Consume<SequenceStart>();
                            while (!parser.Accept<SequenceEnd>(out _)) cfg.Aliases.Add(parser.Consume<Scalar>().Value ?? "");
                            parser.Consume<SequenceEnd>();
                        }
                        else if (k == "ipv4_address") cfg.IPv4Address = parser.Consume<Scalar>().Value;
                        else if (k == "ipv6_address") cfg.IPv6Address = parser.Consume<Scalar>().Value;
                        else if (k == "priority")
                        {
                            var s = parser.Consume<Scalar>().Value;
                            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                                cfg.Priority = n;
                        }
                        else parser.SkipNode();
                    }
                    parser.Consume<MappingEnd>();
                    map[name] = cfg;
                }
                else
                {
                    map[name] = new ServiceNetworkConfig();
                }
            }
            parser.Consume<MappingEnd>();
            return map;
        }

        throw new YamlException("networks must be list or mapping");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var dict = value as IDictionary<string, ServiceNetworkConfig> ?? new Dictionary<string, ServiceNetworkConfig>();
        emitter.Emit(new MappingStart());
        foreach (var kv in dict)
        {
            emitter.Emit(new Scalar(kv.Key));
            emitter.Emit(new MappingStart());
            var v = kv.Value;
            if (v?.Aliases is { Count: > 0 })
            {
                emitter.Emit(new Scalar("aliases"));
                emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
                foreach (var a in v.Aliases) emitter.Emit(new Scalar(a));
                emitter.Emit(new SequenceEnd());
            }
            if (v?.IPv4Address != null) emitter.EmitKV("ipv4_address", v.IPv4Address);
            if (v?.IPv6Address != null) emitter.EmitKV("ipv6_address", v.IPv6Address);
            if (v?.Priority is int pr) emitter.EmitKV("priority", pr.ToString(CultureInfo.InvariantCulture));
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new MappingEnd());
    }
}

sealed class SecretRefsConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(SecretRefs) || type == typeof(List<SecretRef>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var list = new SecretRefs();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            if (parser.Accept<Scalar>(out _))
            {
                var s = parser.Consume<Scalar>().Value;
                list.Add(new SecretRef { Source = s, Raw = s });
            }
            else if (parser.Accept<MappingStart>(out _))
            {
                var sr = new SecretRef();
                parser.Consume<MappingStart>();
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var k = parser.Consume<Scalar>().Value ?? "";
                    var v = parser.Accept<Scalar>(out _) ? parser.Consume<Scalar>().Value : null;
                    if (k == "source") sr.Source = v;
                    else if (k == "target") sr.Target = v;
                    else if (k == "uid") sr.Uid = v;
                    else if (k == "gid") sr.Gid = v;
                    else if (k == "mode") sr.Mode = v;
                    else parser.SkipNode();
                }
                parser.Consume<MappingEnd>();
                list.Add(sr);
            }
            else parser.SkipNode();
        }
        parser.Consume<SequenceEnd>();
        return list;
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var list = value as IEnumerable<SecretRef> ?? Array.Empty<SecretRef>();
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (var s in list)
        {
            if (!string.IsNullOrEmpty(s.Raw) && s.Raw == s.Source) { emitter.Emit(new Scalar(s.Raw)); continue; }
            emitter.Emit(new MappingStart());
            if (s.Source != null) emitter.EmitKV("source", s.Source);
            if (s.Target != null) emitter.EmitKV("target", s.Target);
            if (s.Uid != null) emitter.EmitKV("uid", s.Uid);
            if (s.Gid != null) emitter.EmitKV("gid", s.Gid);
            if (s.Mode != null) emitter.EmitKV("mode", s.Mode);
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new SequenceEnd());
    }
}

sealed class ConfigRefsConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(ConfigRefs) || type == typeof(List<ConfigRef>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var list = new ConfigRefs();
        parser.Consume<SequenceStart>();
        while (!parser.Accept<SequenceEnd>(out _))
        {
            if (parser.Accept<Scalar>(out _))
            {
                var s = parser.Consume<Scalar>().Value;
                list.Add(new ConfigRef { Source = s, Raw = s });
            }
            else if (parser.Accept<MappingStart>(out _))
            {
                var cr = new ConfigRef();
                parser.Consume<MappingStart>();
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var k = parser.Consume<Scalar>().Value ?? "";
                    var v = parser.Accept<Scalar>(out _) ? parser.Consume<Scalar>().Value : null;
                    if (k == "source") cr.Source = v;
                    else if (k == "target") cr.Target = v;
                    else if (k == "uid") cr.Uid = v;
                    else if (k == "gid") cr.Gid = v;
                    else if (k == "mode") cr.Mode = v;
                    else parser.SkipNode();
                }
                parser.Consume<MappingEnd>();
                list.Add(cr);
            }
            else parser.SkipNode();
        }
        parser.Consume<SequenceEnd>();
        return list;
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var list = value as IEnumerable<ConfigRef> ?? Array.Empty<ConfigRef>();
        emitter.Emit(new SequenceStart(null, null, false, SequenceStyle.Block));
        foreach (var c in list)
        {
            if (!string.IsNullOrEmpty(c.Raw) && c.Raw == c.Source) { emitter.Emit(new Scalar(c.Raw)); continue; }
            emitter.Emit(new MappingStart());
            if (c.Source != null) emitter.EmitKV("source", c.Source);
            if (c.Target != null) emitter.EmitKV("target", c.Target);
            if (c.Uid != null) emitter.EmitKV("uid", c.Uid);
            if (c.Gid != null) emitter.EmitKV("gid", c.Gid);
            if (c.Mode != null) emitter.EmitKV("mode", c.Mode);
            emitter.Emit(new MappingEnd());
        }
        emitter.Emit(new SequenceEnd());
    }
}

sealed class ExternalRefConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(ExternalRef);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        if (parser.Accept<Scalar>(out _))
        {
            var enabled = bool.TryParse(parser.Consume<Scalar>().Value, out var b) && b;
            return new ExternalRef { Enabled = enabled };
        }
        if (parser.Accept<MappingStart>(out _))
        {
            var ext = new ExternalRef { Enabled = true };
            parser.Consume<MappingStart>();
            while (!parser.Accept<MappingEnd>(out _))
            {
                var k = parser.Consume<Scalar>().Value ?? "";
                var v = parser.Accept<Scalar>(out _) ? parser.Consume<Scalar>().Value : null;
                if (k == "name") ext.Name = v;
                else parser.SkipNode();
            }
            parser.Consume<MappingEnd>();
            return ext;
        }
        throw new YamlException("external must be boolean or mapping");
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var ext = value as ExternalRef;
        if (ext == null || !ext.Enabled) { emitter.Emit(new Scalar("false")); return; }
        if (string.IsNullOrEmpty(ext.Name)) { emitter.Emit(new Scalar("true")); return; }
        emitter.Emit(new MappingStart());
        emitter.EmitKV("name", ext.Name!);
        emitter.Emit(new MappingEnd());
    }
}

sealed class UlimitsConverter : IYamlTypeConverter
{
    public bool Accepts(Type type) => type == typeof(UlimitsMap) || type == typeof(Dictionary<string, UlimitValue>);

    public object? ReadYaml(IParser parser, Type type, ObjectDeserializer objectDeserializer)
    {
        var map = new UlimitsMap();
        parser.Consume<MappingStart>();
        while (!parser.Accept<MappingEnd>(out _))
        {
            var name = parser.Consume<Scalar>().Value ?? "";
            if (parser.Accept<Scalar>(out _))
            {
                var s = parser.Consume<Scalar>().Value ?? "0";
                if (!long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) n = 0;
                map[name] = new UlimitValue { Soft = n, Hard = n };
            }
            else if (parser.Accept<MappingStart>(out _))
            {
                var ul = new UlimitValue();
                parser.Consume<MappingStart>();
                while (!parser.Accept<MappingEnd>(out _))
                {
                    var k = parser.Consume<Scalar>().Value ?? "";
                    var v = parser.Consume<Scalar>().Value ?? "0";
                    if (k == "soft") { if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) ul.Soft = n; }
                    else if (k == "hard") { if (long.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n)) ul.Hard = n; }
                    else parser.SkipNode();
                }
                parser.Consume<MappingEnd>();
                map[name] = ul;
            }
            else parser.SkipNode();
        }
        parser.Consume<MappingEnd>();
        return map;
    }

    public void WriteYaml(IEmitter emitter, object? value, Type type, ObjectSerializer objectSerializer)
    {
        var dict = value as IDictionary<string, UlimitValue> ?? new Dictionary<string, UlimitValue>();
        emitter.Emit(new MappingStart());
        foreach (var kv in dict)
        {
            emitter.Emit(new Scalar(kv.Key));
            var u = kv.Value;
            if (u == null || u.Soft == u.Hard)
            {
                var n = (u?.Soft ?? u?.Hard ?? 0).ToString(CultureInfo.InvariantCulture);
                emitter.Emit(new Scalar(n));
            }
            else
            {
                emitter.Emit(new MappingStart());
                if (u.Soft.HasValue) emitter.EmitKV("soft", u.Soft.Value.ToString(CultureInfo.InvariantCulture));
                if (u.Hard.HasValue) emitter.EmitKV("hard", u.Hard.Value.ToString(CultureInfo.InvariantCulture));
                emitter.Emit(new MappingEnd());
            }
        }
        emitter.Emit(new MappingEnd());
    }
}

// small emitter helper:
static class EmitExt
{
    public static void EmitKV(this IEmitter emitter, string k, string v)
    {
        emitter.Emit(new Scalar(k));
        emitter.Emit(new Scalar(v));
    }
}
