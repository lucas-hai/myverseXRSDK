using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

namespace MyVerseXRSDK
{
    /// <summary>
    /// SDP 文本处理：H.264 强制 + BWE 上限。
    /// com.unity.webrtc 3.0.0-pre.x 可能默认选 VP8（issue #990），必须客户端 munge
    /// SDP 强制 H.264，否则 Pico 走软编 VP8 导致 CPU 爆掉。
    /// </summary>
    internal static class SdpMunger
    {
        /// <summary>
        /// SDP 是否包含 H.264 codec 声明。
        /// 用于 ForceH264Only 之前的预检：若 com.unity.webrtc 在该平台未启用 H.264，
        /// 直接调 ForceH264Only 会把 m=video payload list 删空，mediamtx 拒绝
        /// </summary>
        public static bool ContainsH264(string sdp)
        {
            if (string.IsNullOrEmpty(sdp)) return false;
            return Regex.IsMatch(sdp, @"^a=rtpmap:\d+\s+H264/", RegexOptions.IgnoreCase | RegexOptions.Multiline);
        }

        /// <summary>
        /// 只保留 H.264（及其 RTX 重传 payload），删除其他视频 codec 的所有 payload。
        /// 用白名单而非黑名单：com.unity.webrtc 输出 SDP 里 RTX payload（a=rtpmap:N rtx/90000 +
        /// a=fmtp:N apt=PT）若指向被删的 VP8/VP9 payload，会导致 libwebrtc 报
        /// "Failed to set local video description recv parameters"，必须一并删掉。
        /// </summary>
        public static string ForceH264Only(string sdp)
        {
            if (string.IsNullOrEmpty(sdp)) return sdp;

            var lines = SplitSdpLines(sdp);

            // Pass 1: 找出所有 H.264 的 payload type
            var h264Payloads = new HashSet<string>();
            foreach (var line in lines)
            {
                var m = Regex.Match(line, @"^a=rtpmap:(\d+)\s+H264/", RegexOptions.IgnoreCase);
                if (m.Success) h264Payloads.Add(m.Groups[1].Value);
            }

            // Pass 2: 找出指向 H.264 的 RTX payload —— a=fmtp:RTX_PT apt=H264_PT
            // 这些 RTX 必须连同 H.264 一起保留，否则 m=video 行的 RTX payload 引用会断裂
            var rtxForH264 = new HashSet<string>();
            foreach (var line in lines)
            {
                // RFC 4566 允许 `apt = 96` 写法（key/value 间空格）；正则容空格，避免漏 RTX 导致 m=video payload 引用断裂
                var fmtp = Regex.Match(line, @"^a=fmtp:(\d+)\s+apt\s*=\s*(\d+)", RegexOptions.IgnoreCase);
                if (fmtp.Success && h264Payloads.Contains(fmtp.Groups[2].Value))
                {
                    rtxForH264.Add(fmtp.Groups[1].Value);
                }
            }

            var keepPayloads = new HashSet<string>(h264Payloads);
            foreach (var pt in rtxForH264) keepPayloads.Add(pt);

            // Pass 3: 用 currentMedia 状态机分段处理——
            // 只在 m=video 段重写 payload list + 过滤非 keep 的 a=rtpmap/fmtp/rtcp-fb；
            // m=audio / m=application 等其它段原样保留。
            // 必要性：旧实现不区分 media section，会把 audio 段的 opus rtpmap/fmtp/rtcp-fb
            // 误判为"指向非 H.264 payload"而删除，导致 mediamtx 拿不到 opus codec 描述 → 协商失败/音频静音。
            var sb = new StringBuilder();
            string currentMedia = null;  // null = session-level header；进入 m= 行后切换
            foreach (var line in lines)
            {
                if (line.StartsWith("m="))
                {
                    var parts = line.Split(' ');
                    // m=<media> <port> <proto> <fmt...>；parts[0] = "m=video" 等
                    currentMedia = parts[0].Length > 2 ? parts[0].Substring(2) : null;

                    if (currentMedia == "video")
                    {
                        // 仅 video 行需要按 keepPayloads 裁剪 payload list
                        var kept = new List<string>();
                        for (int i = 0; i < parts.Length; i++)
                        {
                            if (i < 3) { kept.Add(parts[i]); continue; }  // m=video 9 UDP/...
                            if (keepPayloads.Contains(parts[i])) kept.Add(parts[i]);
                        }
                        sb.Append(string.Join(" ", kept));
                        sb.Append("\r\n");
                        continue;
                    }
                    sb.Append(line);
                    sb.Append("\r\n");
                    continue;
                }

                // a=rtpmap / a=fmtp / a=rtcp-fb 过滤：只在 video section 内生效，
                // 否则会误伤 audio section 中 opus 等动态 PT 的属性行
                if (currentMedia == "video")
                {
                    var attrPt = Regex.Match(line, @"^a=(?:rtpmap|fmtp|rtcp-fb):(\d+)");
                    if (attrPt.Success && !keepPayloads.Contains(attrPt.Groups[1].Value))
                    {
                        continue;
                    }
                }

                sb.Append(line);
                sb.Append("\r\n");
            }

            return sb.ToString();
        }

        /// <summary>
        /// 在 m=video 段内按 RFC 4566 §5 规范行序（m= → i=* → c=* → b=* → k=* → a=*）设置 b=AS:{kbps}。
        /// 仅操作 m=video 段，绝不误改 session 级或 m=audio 段的 b=AS 行；重复调用幂等；kbps&lt;=0 跳过不动 SDP。
        /// </summary>
        public static string SetBandwidth(string sdp, int kbps)
        {
            if (string.IsNullOrEmpty(sdp)) return sdp;
            if (kbps <= 0) return sdp;

            var lines = SplitSdpLines(sdp);
            var sb = new StringBuilder(sdp.Length + 32);
            bool inVideo = false;
            bool handledVideo = false;
            bool bandwidthEmitted = false;

            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.StartsWith("m="))
                {
                    if (inVideo && !bandwidthEmitted)
                    {
                        sb.Append($"b=AS:{kbps}\r\n");
                        bandwidthEmitted = true;
                    }

                    bool isVideoSection = !handledVideo && (line == "m=video" || line.StartsWith("m=video "));
                    inVideo = isVideoSection;
                    if (isVideoSection) handledVideo = true;

                    sb.Append(line).Append("\r\n");
                    continue;
                }

                if (inVideo)
                {
                    // 移除 m=video 段内已有的 b=AS: 行，统一在标准位置输出一次
                    if (Regex.IsMatch(line, @"^b=AS:\d+"))
                    {
                        continue;
                    }

                    // RFC 4566：i= 与 c= 必须排在 b= 之前；遇到其余行（如 k= / a=）前先插入 b=AS:
                    if (!bandwidthEmitted && !line.StartsWith("i=") && !line.StartsWith("c="))
                    {
                        sb.Append($"b=AS:{kbps}\r\n");
                        bandwidthEmitted = true;
                    }
                }

                sb.Append(line).Append("\r\n");
            }

            if (inVideo && !bandwidthEmitted)
            {
                sb.Append($"b=AS:{kbps}\r\n");
            }

            return sb.ToString();
        }

        /// <summary>
        /// 校验 SDP 的 m=video 段是否仍含有效的主视频编码 payload：
        /// 1) 存在 m=video 行且 payload 列表非空；
        /// 2) m=video 段内至少有一条非 rtx/red/ulpfec 的主视频编码 a=rtpmap:&lt;PT&gt; 指向 m=video 声明的 payload。
        /// </summary>
        public static bool ValidateVideoPayload(string sdp)
        {
            if (string.IsNullOrEmpty(sdp)) return false;

            var lines = SplitSdpLines(sdp);
            string currentMedia = null;
            HashSet<string> videoPayloads = null;

            foreach (var line in lines)
            {
                if (line.StartsWith("m="))
                {
                    var parts = line.Split(new[] { ' ', '\t' }, System.StringSplitOptions.RemoveEmptyEntries);
                    currentMedia = parts[0].Length > 2 ? parts[0].Substring(2) : null;
                    if (currentMedia == "video" && videoPayloads == null)
                    {
                        videoPayloads = new HashSet<string>();
                        for (int i = 3; i < parts.Length; i++)
                        {
                            videoPayloads.Add(parts[i]);
                        }
                        if (videoPayloads.Count == 0) return false;
                    }
                    continue;
                }

                if (currentMedia == "video" && videoPayloads != null)
                {
                    var rm = Regex.Match(line, @"^a=rtpmap:(\d+)\s+([^/\s]+)/", RegexOptions.IgnoreCase);
                    if (!rm.Success) continue;
                    string pt = rm.Groups[1].Value;
                    string codec = rm.Groups[2].Value;
                    if (!videoPayloads.Contains(pt)) continue;
                    if (string.Equals(codec, "rtx", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(codec, "red", System.StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(codec, "ulpfec", System.StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// 校验 SDP 是否包含有效音频 section 且声明了 Opus codec。
        /// 避免音视频双轨挂载异常时只以残缺音频或单视频能力建连。
        /// </summary>
        public static bool ContainsAudioOpus(string sdp)
        {
            if (string.IsNullOrEmpty(sdp)) return false;

            var lines = SplitSdpLines(sdp);
            string currentMedia = null;
            HashSet<string> audioPayloads = null;

            foreach (var line in lines)
            {
                if (line.StartsWith("m="))
                {
                    var parts = line.Split(' ');
                    currentMedia = parts[0].Length > 2 ? parts[0].Substring(2) : null;
                    if (currentMedia == "audio")
                    {
                        audioPayloads = new HashSet<string>();
                        for (int i = 3; i < parts.Length; i++)
                        {
                            if (!string.IsNullOrEmpty(parts[i])) audioPayloads.Add(parts[i]);
                        }
                    }
                    continue;
                }

                if (currentMedia == "audio" && audioPayloads != null && audioPayloads.Count > 0)
                {
                    var m = Regex.Match(line, @"^a=rtpmap:(\d+)\s+opus/", RegexOptions.IgnoreCase);
                    if (m.Success && audioPayloads.Contains(m.Groups[1].Value))
                    {
                        return true;
                    }
                }
            }
            return false;
        }

        /// <summary>
        /// 兼容 CRLF / LF 行尾并过滤空行（含 Split 末尾产生的空字符串）。
        /// 必须过滤空行，否则 sb 重组后会出现 "\r\n\r\n"（空 SDP 行），
        /// com.unity.webrtc 的 SetLocalDescription 会报 "Invalid SDP line"。
        /// </summary>
        private static string[] SplitSdpLines(string sdp)
        {
            var normalized = sdp.Replace("\r\n", "\n");
            return normalized.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries);
        }
    }
}
