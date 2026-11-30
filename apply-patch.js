#!/usr/bin/env node
/**
 * computer-info-collector 定制补丁（服务端 + 后台页面）
 * 用法：在克隆后的项目根目录运行  node apply-patch.js
 * 会对 server.js 与 public/admin.html 做精确字符串替换；
 * 任何一处匹配失败都会立即报错并退出，不会产生半成品。
 * 运行前建议先 git init / 备份原文件。
 */
const fs = require('fs');
const path = require('path');

let failed = false;

function replaceOnce(file, from, to, label) {
  let text;
  try {
    text = fs.readFileSync(file, 'utf8');
  } catch (e) {
    console.error(`[读取失败] ${file}: ${e.message}`);
    failed = true;
    return;
  }
  const count = text.split(from).length - 1;
  if (count !== 1) {
    console.error(`[匹配失败] ${label} @ ${file}: 期望 1 处，实际 ${count} 处`);
    failed = true;
    return;
  }
  fs.writeFileSync(file, text.replace(from, to), 'utf8');
  console.log(`[OK] ${label}`);
}

// ============ server.js ============
const server = 'server.js';

replaceOnce(server,
`  os_build TEXT DEFAULT '',
  cpu TEXT DEFAULT '',`,
`  os_build TEXT DEFAULT '',
  os_install_date TEXT DEFAULT '',
  motherboard TEXT DEFAULT '',
  motherboard_serial TEXT DEFAULT '',
  gpu TEXT DEFAULT '',
  monitor_model TEXT DEFAULT '',
  cpu TEXT DEFAULT '',`,
'建表新增 5 列');

replaceOnce(server,
`  if (!cols.find((c) => c.name === 'changes_json')) {
    db.exec("ALTER TABLE records ADD COLUMN changes_json TEXT DEFAULT '[]'");
  }
}`,
`  if (!cols.find((c) => c.name === 'changes_json')) {
    db.exec("ALTER TABLE records ADD COLUMN changes_json TEXT DEFAULT '[]'");
  }
  // 本次补丁新增字段：旧库自动补列
  for (const [name, ddl] of [
    ['os_install_date', "ALTER TABLE records ADD COLUMN os_install_date TEXT DEFAULT ''"],
    ['motherboard', "ALTER TABLE records ADD COLUMN motherboard TEXT DEFAULT ''"],
    ['motherboard_serial', "ALTER TABLE records ADD COLUMN motherboard_serial TEXT DEFAULT ''"],
    ['gpu', "ALTER TABLE records ADD COLUMN gpu TEXT DEFAULT ''"],
    ['monitor_model', "ALTER TABLE records ADD COLUMN monitor_model TEXT DEFAULT ''"],
  ]) {
    if (!cols.find((c) => c.name === name)) db.exec(ddl);
  }
}`,
'旧库迁移补列');

replaceOnce(server,
`  ['os_build', '系统版本'], ['cpu', 'CPU'], ['logged_user', '当前登录用户'],`,
`  ['os_build', '系统版本'], ['os_install_date', '系统安装日期'],
  ['motherboard', '主板'], ['motherboard_serial', '主板序列号'],
  ['gpu', '显卡'], ['monitor_model', '显示器型号'],
  ['cpu', 'CPU'], ['logged_user', '当前登录用户'],`,
'变化检测字段');

replaceOnce(server,
`    os_build: row.os_build,
    cpu: row.cpu,`,
`    os_build: row.os_build,
    os_install_date: row.os_install_date || '',
    motherboard: row.motherboard || '',
    motherboard_serial: row.motherboard_serial || '',
    gpu: row.gpu || '',
    monitor_model: row.monitor_model || '',
    cpu: row.cpu,`,
'rowOut 输出字段');

replaceOnce(server,
`    os_version: s(b.os_version),
    os_build: s(b.os_build),
    cpu: s(b.cpu),`,
`    os_version: s(b.os_version),
    os_build: s(b.os_build),
    os_install_date: s(b.os_install_date),
    motherboard: s(b.motherboard),
    motherboard_serial: s(b.motherboard_serial),
    gpu: s(b.gpu),
    monitor_model: s(b.monitor_model),
    cpu: s(b.cpu),`,
'上报接口解析新字段');

replaceOnce(server,
`         OR department LIKE ? OR serial LIKE ? OR logged_user LIKE ? OR device_type LIKE ?
      ORDER BY reported_at DESC
    \`).all(like, like, like, like, like, like, like, like);`,
`         OR department LIKE ? OR serial LIKE ? OR logged_user LIKE ? OR device_type LIKE ?
         OR motherboard LIKE ? OR motherboard_serial LIKE ? OR gpu LIKE ?
         OR monitor_model LIKE ? OR os_install_date LIKE ?
      ORDER BY reported_at DESC
    \`).all(like, like, like, like, like, like, like, like,
            like, like, like, like, like);`,
'搜索覆盖新字段');

replaceOnce(server,
`    { header: '系统版本号', key: 'os_build', width: 16 },
    { header: '当前登录用户', key: 'logged_user', width: 18 },`,
`    { header: '系统版本号', key: 'os_build', width: 16 },
    { header: '系统安装日期', key: 'os_install_date', width: 14 },
    { header: '主板', key: 'motherboard', width: 26 },
    { header: '主板序列号', key: 'motherboard_serial', width: 20 },
    { header: '显卡', key: 'gpu', width: 30 },
    { header: '显示器型号', key: 'monitor_model', width: 24 },
    { header: '当前登录用户', key: 'logged_user', width: 18 },`,
'Excel 表头新增列');

replaceOnce(server,
`      os_version: r.os_version,
      os_build: r.os_build,
      logged_user: r.logged_user,`,
`      os_version: r.os_version,
      os_build: r.os_build,
      os_install_date: r.os_install_date,
      motherboard: r.motherboard,
      motherboard_serial: r.motherboard_serial,
      gpu: r.gpu,
      monitor_model: r.monitor_model,
      logged_user: r.logged_user,`,
'Excel 行数据新增值');

replaceOnce(server,
`      disk_detail: disks.map((d) => \`\${d.model || ''} \${d.size_gb || '?'}GB SN:\${d.serial || ''}\`).join('\\n'),`,
`      disk_detail: disks.map((d) => \`\${d.model || ''} \${d.size_gb || '?'}GB SN:\${d.serial || ''}\${d.serial_source === 'smartctl' ? ' (物理)' : ' (WMI)'}\`).join('\\n'),`,
'Excel 硬盘 SN 标注来源');

// ============ public/admin.html ============
const admin = path.join('public', 'admin.html');

replaceOnce(admin,
`          <th>操作系统</th><th>当前登录用户</th><th>使用人</th><th>部门</th><th>IP 地址</th>`,
`          <th>操作系统</th><th>显卡</th><th>当前登录用户</th><th>使用人</th><th>部门</th><th>IP 地址</th>`,
'列表表头加显卡');

replaceOnce(admin,
`      <td class="wrap">\${chgWrap(r, 'os_version', naHtml(r.os_version))}</td>
      <td>\${chgWrap(r, 'logged_user', naHtml(r.logged_user))}</td>`,
`      <td class="wrap">\${chgWrap(r, 'os_version', naHtml(r.os_version))}</td>
      <td class="wrap">\${chgWrap(r, 'gpu', naHtml(r.gpu))}</td>
      <td>\${chgWrap(r, 'logged_user', naHtml(r.logged_user))}</td>`,
'列表行加显卡');

replaceOnce(admin,
`      \${infoItem(d, '操作系统', ['os_version', 'os_build'], \`\${esc(d.os_version)}（\${esc(d.os_build)}）\`)}
      \${infoItem(d, 'CPU', 'cpu', esc(d.cpu) || '—')}`,
`      \${infoItem(d, '操作系统', ['os_version', 'os_build'], \`\${esc(d.os_version)}（\${esc(d.os_build)}）\`)}
      \${infoItem(d, '系统安装日期', 'os_install_date', esc(d.os_install_date) || '—')}
      \${infoItem(d, '主板', 'motherboard', esc(d.motherboard) || '—')}
      \${infoItem(d, '主板序列号', 'motherboard_serial', esc(d.motherboard_serial) || '—')}
      \${infoItem(d, '显卡', 'gpu', esc(d.gpu) || '—')}
      \${infoItem(d, '显示器型号', 'monitor_model', esc(d.monitor_model) || '—')}
      \${infoItem(d, 'CPU', 'cpu', esc(d.cpu) || '—')}`,
'详情弹窗新增 5 项');

replaceOnce(admin,
`  const diskRows = (d.disks || []).map(k => \`<tr>
    <td>\${esc(k.model)}</td><td>\${esc(k.interface)}</td>
    <td><b>\${esc(k.size_gb)}</b> GB</td><td>\${esc(k.serial)}</td></tr>\`).join('');`,
`  const diskRows = (d.disks || []).map(k => \`<tr>
    <td>\${esc(k.model)}</td><td>\${esc(k.interface)}</td>
    <td><b>\${esc(k.size_gb)}</b> GB</td>
    <td>\${esc(k.serial)}\${k.serial_source === 'smartctl' ? ' <span class="badge desktop">物理</span>' : ''}</td>
    <td>\${esc(k.serial_wmi || '')}</td></tr>\`).join('');`,
'详情硬盘表显示 SN 来源');

replaceOnce(admin,
`    <table class="inner"><thead><tr><th>型号</th><th>接口</th><th>容量</th><th>序列号 SN</th></tr></thead>
    <tbody>\${diskRows || '<tr><td colspan="4" style="color:#b6c6d9">无数据</td></tr>'}</tbody></table>`,
`    <table class="inner"><thead><tr><th>型号</th><th>接口</th><th>容量</th><th>序列号 SN(物理优先)</th><th>WMI 原始 SN</th></tr></thead>
    <tbody>\${diskRows || '<tr><td colspan="5" style="color:#b6c6d9">无数据</td></tr>'}</tbody></table>`,
'详情硬盘表头加来源列');

if (failed) {
  console.error('\n补丁未完全应用，请检查上面的失败项（常见原因：源码版本与补丁不一致）。');
  process.exit(1);
}
console.log('\n全部补丁应用成功。请执行 syntax 检查： node --check server.js');
