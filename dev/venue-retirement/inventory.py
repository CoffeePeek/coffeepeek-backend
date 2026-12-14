#!/usr/bin/env python3
"""Read only. No raw identifiers, URLs, credentials, queue payloads or command errors logged."""
import json, subprocess, sys, re
def call(args, data=None):
    return subprocess.run(args, input=data, text=True, capture_output=True, check=True, timeout=60).stdout
def db(name, sql):
    q="BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY; SET LOCAL statement_timeout='10s'; SET LOCAL lock_timeout='2s';\n"+sql+"\nROLLBACK;"
    return call(["docker","exec","-i",pg,"sh","-ec",'exec psql -X -qAt -v ON_ERROR_STOP=1 -U "${POSTGRES_USER:-postgres}" -d "$1"',"sh",name],q)
def pair_counts(name):
    lines=db(name,"""
SELECT format('SELECT %L,count(*) FROM %I.%I %s', t.table_name, t.table_schema, t.table_name,
CASE WHEN t.table_name='wolverine_incoming_envelopes' THEN 'WHERE status IS DISTINCT FROM ''Handled''' ELSE '' END)
FROM information_schema.tables t WHERE t.table_schema='wolverine' AND t.table_name IN ('wolverine_incoming_envelopes','wolverine_outgoing_envelopes','wolverine_dead_letters')
\\gexec
""")
    rows = dict(line.split('|') for line in lines.splitlines())
    return bus_counts(rows)
def bus_counts(rows):
    prefix = 'wolverine_'
    return {k:int(rows[prefix+k]) if prefix+k in rows else None
            for k in ('incoming_envelopes','outgoing_envelopes','dead_letters')}


def inspect():
    report=json.loads(db("cpmoderationdb", """
SELECT json_build_object('total',count(*),'pending',count(*) FILTER(WHERE "QueueStatus"=0),
'skipped',count(*) FILTER(WHERE "QueueStatus"=1),'published',count(*) FILTER(WHERE "QueueStatus"=2),
'rejected',count(*) FILTER(WHERE "QueueStatus"=3),
'unconfirmed',count(*) FILTER(WHERE "QueueStatus"=2 AND "ResultingShopId" IS NULL),
'links',count("ResultingShopId"),'menus',count("Menu"),
'pairs',(SELECT count(*) FROM public."ShopImportDuplicateSuggestions"),
'inbound_fk',(SELECT count(*) FROM pg_constraint WHERE contype='f' AND confrelid IN ('public."ShopImportCandidates"'::regclass,'public."ShopImportDuplicateSuggestions"'::regclass)),
'custom_triggers',(SELECT count(*) FROM pg_trigger WHERE NOT tgisinternal AND tgrelid IN ('public."ShopImportCandidates"'::regclass,'public."ShopImportDuplicateSuggestions"'::regclass)))
FROM public."ShopImportCandidates";
"""))
    candidates=dict(line.split('|') for line in db("cpmoderationdb", """SELECT "Id","ResultingShopId" FROM public."ShopImportCandidates";""").splitlines())
    shops=dict(line.split('|') for line in db("cpshopsdb", """SELECT "Id","ModerationId" FROM public."Shops";""").splitlines())
    if len(candidates)!=report['total']: raise ValueError()
    report.update(shops=len(shops),linked_by_moderation=sum(x in candidates for x in shops.values()),
                  unresolved_links=sum(bool(y) and shops.get(y)!=x for x,y in candidates.items()),
                  unmatched_shop_refs=sum(x in candidates and candidates[x]!=y for y,x in shops.items()))
    report["ocr"]=json.loads(db("cpshopsdb", """SELECT json_build_object('active',count(*) FILTER(WHERE "Status" IN (0,1,2)),'failed',count(*) FILTER(WHERE "Status"=5),'total',count(*)) FROM public."MenuOcrJobs" WHERE "SourceKind"=1;"""))
    report["bus"]={n:pair_counts(n) for n in ("cpmoderationdb","cpshopsdb")}
    return report

def service(name):
    ids=call(['docker','ps','--no-trunc','-q','--filter','label=com.docker.compose.project=coffeepeek',
              '--filter','label=com.docker.compose.service='+name]).splitlines()
    if len(ids)!=1 or not re.fullmatch('[a-f0-9]{64}',ids[0]):
        raise ValueError()
    return ids[0]


def check_revision(revision):
    if not re.fullmatch('[a-f0-9]{40}',revision):
        raise ValueError()
    for name in ('shops','moderation','gateway'):
        image=call(['docker','inspect','--format','{{.Config.Image}}',service(name)]).strip()
        if not image.endswith(':sha-'+revision):
            raise ValueError()


def rabbit_counts(rows):
    if not isinstance(rows,list) or not rows:
        raise ValueError()
    counts=dict(queues=len(rows),ready=0,unacked=0,legacy_queues=0,legacy_ready=0,legacy_unacked=0)
    for row in rows:
        ready,unacked=row['messages_ready'],row['messages_unacknowledged']
        if any(type(n) is not int or n<0 for n in (ready,unacked)):
            raise ValueError()
        counts['ready']+=ready
        counts['unacked']+=unacked
        if re.search('importcandidate|importshop|parsemenu|menuparsed',re.sub('[^a-z]','',row['name'].lower())):
            counts['legacy_queues']+=1
            counts['legacy_ready']+=ready
            counts['legacy_unacked']+=unacked
    return counts


def report(revision):
    check_revision(revision)
    summary=inspect()
    try:
        raw=call(['docker','exec',service('rabbitmq'),'sh','-ec',
                  'exec rabbitmqctl -q list_queues -p "${RABBITMQ_DEFAULT_VHOST:-/}" name messages_ready messages_unacknowledged --formatter json'])
        summary['rabbit']=rabbit_counts(json.loads(raw))
    except Exception:
        summary['rabbit']=None
    check_revision(revision)
    return summary


if __name__=='__main__':
    try:
        pg=service('postgres')
        result=report(sys.argv[1])
        print(json.dumps(result,sort_keys=True))
        if not result['rabbit'] or any(None in values.values() for values in result['bus'].values()):
            sys.exit('Incomplete counters; never assume missing values are zero')
    except Exception:
        sys.exit("Read-only preflight incomplete")
