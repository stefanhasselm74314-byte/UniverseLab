package de.universelab.chatarchiv;

import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.concurrent.CancellationException;
import java.util.function.BooleanSupplier;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** Local topic suggestions and verbatim excerpts of the current visible text. */
final class ProjectAtlas {
    private static final String[] TOPICS = {"UniverseLab", "Küche", "Fotografie & Bildbearbeitung",
            "Lernplattform", "ChatArchiv", "Audio & Musik", "Android & Windows"};
    private static final String[] TERMS = {
            "universelab|hyperzeit|hzt(?:-m0|-full)?|hpvs|2t-0[0-9]|gravitation|quantenmechanik",
            "küche|küchen[a-zäöüß]*|speisepl[aä]n[a-z]*|garzeiten|konvektomat|warenanforderung[a-z]*|rezept[a-z]*",
            "fotolabor|bildanimator|kamera[a-z]*|camera2|fotofilter|fotografie|bildbearbeitung",
            "lernplattform|curriculum|lernmodul[a-z]*|lernziel[a-z]*|kompetenzbaum|lehrplan",
            "chatarchiv|chat-archiv|forschungsnavigator|chatbackup|chat-export|chatgpt-export",
            "gitarre[a-z]*|kopfhörer|poweramp|aptx|musik|equalizer|audio",
            "android|windows|apk|winforms|kotlin|gradle"
    };
    private static Pattern words(String s) { return Pattern.compile("(?iu)(?<![\\p{L}\\p{N}])(?:" + s + ")(?![\\p{L}\\p{N}])"); }
    private static final Pattern[] RULES = Arrays.stream(TERMS).map(ProjectAtlas::words).toArray(Pattern[]::new);
    private static final Pattern CORRECTION = words("korrektur|korrigiert|widerrufen|zurückgenommen|überholt");
    private static final Pattern OPEN = words("offen|ausstehend|ungeklärt|todo|noch zu prüfen|noch offen");
    private static final Pattern DONE = words("beschlossen|getestet|erstellt|abgeschlossen|bestätigt|wiederhergestellt");
    private static final Pattern NEGATED_DONE = Pattern.compile("(?iu)\\b(?:nicht|nie|kein\\w*|unbestätigt)\\b");
    private static final Pattern BREAK = Pattern.compile("\\R");
    static final class Quote {
        final String label, text, role;
        final int number;
        Quote(String label, String text, String role, int number) {
            this.label=label; this.text=text; this.role=role; this.number=number;
        }
    }
    static final class Summary {
        final List<String> topics;
        final List<Quote> quotes;
        final int messages;
        Summary(List<String> topics, List<Quote> quotes, int messages) {
            this.topics=topics; this.quotes=quotes; this.messages=messages;
        }
    }
    static Summary summarize(String title, List<ConversationLogic.Message> messages, BooleanSupplier stop) {
        int[] scores = new int[RULES.length];
        int[] bodyHits = new int[RULES.length];
        Quote first=null, latest=null, correction=null, open=null, done=null;
        for (int j=0;j<RULES.length;j++) if (RULES[j].matcher(title).find()) scores[j]=8;
        for (int i=0;i<messages.size();i++) {
            if (stop.getAsBoolean()) throw new CancellationException();
            ConversationLogic.Message m=messages.get(i);
            String body=m.body;
            for (int j=0;j<RULES.length;j++)
                if (bodyHits[j]<4 && RULES[j].matcher(body).find()) { bodyHits[j]++; scores[j]++; }
            java.util.Iterator<String> lines=BREAK.splitAsStream(body).iterator();
            while (lines.hasNext()) {
                if (stop.getAsBoolean()) throw new CancellationException();
                String line=lines.next().trim();
                if (line.isEmpty()) continue;
                Matcher change=CORRECTION.matcher(line), pending=OPEN.matcher(line), result=DONE.matcher(line);
                if (change.find()) correction=quote("Korrekturhinweis",line,change.start(),m,i);
                else if (pending.find()) open=quote("Aussage zum Prüfstand",line,pending.start(),m,i);
                else if (result.find() && !NEGATED_DONE.matcher(line).find())
                    done=quote("Berichtetes Ergebnis",line,result.start(),m,i);
                if (first==null) first=quote("Einstieg",line,0,m,i);
                if (line.length()>=18 || latest==null) latest=quote("Aus dem Verlauf",line,0,m,i);
            }
        }
        List<String> tags=new ArrayList<>();
        List<Integer> order=new ArrayList<>();
        for (int j=0;j<RULES.length;j++) if (scores[j]>0) order.add(j);
        order.sort((a,b)->Integer.compare(scores[b],scores[a]));
        for (int j:order) if (tags.size()<3) tags.add(TOPICS[j]);
        if (tags.isEmpty()) tags.add("Ohne Themenzuordnung");
        List<Quote> selected=new ArrayList<>();
        for (Quote q:new Quote[]{correction,open,done,first,latest}) {
            if (q==null) continue;
            boolean duplicate=false;
            for (Quote old:selected) if(old.number==q.number && old.text.equals(q.text)) duplicate=true;
            if (!duplicate) selected.add(q);
        }
        Collections.sort(selected,(a,b)->Integer.compare(a.number,b.number));
        return new Summary(tags,selected,messages.size());
    }
    private static Quote quote(String label,String line,int at,ConversationLogic.Message msg,int index) {
        int from=Math.max(0,at-80), to=Math.min(line.length(),from+300);
        if (from>0 && Character.isLowSurrogate(line.charAt(from))) from--;
        if (to<line.length() && Character.isLowSurrogate(line.charAt(to))) to--;
        return new Quote(label,line.substring(from,to),msg.role,index+1);
    }
    static boolean matches(Quote quote, List<ConversationLogic.Message> messages) {
        if (quote.number < 1 || quote.number > messages.size()) return false;
        ConversationLogic.Message message = messages.get(quote.number - 1);
        return message.role.equals(quote.role) && message.body.contains(quote.text);
    }

    private ProjectAtlas(){}
}
