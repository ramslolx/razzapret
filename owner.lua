local function hex(addr)
    return (addr:gsub(".",function(c) return string.format("%02X",c:byte()) end))
end
local function selected(d)
    local p=d.dis
    if not p or not (p.ip or p.ip6) then return false end
    local sport,dport,kind
    if p.tcp then
        sport,dport,kind=p.tcp.th_sport,p.tcp.th_dport,"T"
    elseif p.udp then
        sport,dport,kind=p.udp.uh_sport,p.udp.uh_dport,"U"
    else return false end
    local src,dst=dis_ipsrc(p),dis_ipdst(p)
    if not d.outgoing then src,dst,sport,dport=dst,src,dport,sport end
    io.stdout:write(string.format("\nRZ_OWNER %s %s %d %s %d\n",kind,hex(src),sport,hex(dst),dport))
    io.stdout:flush()
    return (io.stdin:read("*l") or ""):gsub("\r","")=="1"
end
function rz_wrap(name)
    local original=assert(_G[name],name)
    _G["rz_"..name]=function(ctx,d)
        if selected(d) then return original(ctx,d) end
    end
end
