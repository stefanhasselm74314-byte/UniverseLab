package de.universelab.chatarchiv;

import org.json.JSONArray;
import org.json.JSONObject;
import org.json.JSONException;
import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.StandardCopyOption;
import java.nio.file.AtomicMoveNotSupportedException;
import java.util.*;

final class ProjectTags {
    private static final String FIELD="project_tags";
    private static final int LIMIT=16*1024*1024;

    private static JSONObject read(File file) throws IOException, JSONException {
        if (!file.exists()) return new JSONObject().put("format","universelab-research-register")
                .put("version",1).put("entries",new JSONArray());
        if (file.length()>LIMIT) throw new IOException("Register zu groß");
        JSONObject root=new JSONObject(new String(Files.readAllBytes(file.toPath()),StandardCharsets.UTF_8));
        if (!"universelab-research-register".equals(root.optString("format")) || root.optInt("version")!=1
                || root.optJSONArray("entries")==null) throw new IOException("Registerformat unbekannt");
        if (root.has(FIELD)) root.getJSONObject(FIELD);
        return root;
    }

    static synchronized Map<String,List<String>> load(File f) throws IOException {
        Map<String,List<String>> all=new LinkedHashMap<>();
        try {
            JSONObject group=read(f).optJSONObject(FIELD);
            if (group==null) return all;
            for (Iterator<String> it=group.keys();it.hasNext();) {
                String id=it.next();
                JSONArray tags=group.getJSONArray(id);
                List<String> names=new ArrayList<>();
                for(int i=0;i<tags.length();i++) names.add(tags.getString(i));
                all.put(id,names);
            }
            return all;
        } catch(JSONException e){throw new IOException("Themenzuordnung nicht lesbar",e);}
    }

    static synchronized void set(File f,String id,List<String> names) throws IOException {
        try {
            JSONObject root=read(f), tags=root.optJSONObject(FIELD);
            if(tags==null) tags=new JSONObject();
            JSONArray values=new JSONArray();
            for(String name:new LinkedHashSet<>(names)) {
                if(name.isEmpty() || name.length()>80 || name.matches("(?s).*\\p{Cntrl}.*")) throw new IOException("Ein Themenname muss 1 bis 80 druckbare Zeichen enthalten.");
                values.put(name);
            }
            if(values.length()>20) throw new IOException("Maximal 20 Themen je Chat");
            if(values.length()==0) tags.remove(id); else tags.put(id,values);
            root.put(FIELD,tags);
            write(f,root);
        } catch(JSONException e){throw new IOException("Themenzuordnung nicht speicherbar",e);}
    }

    static synchronized void storeRecords(File f,JSONArray records) throws IOException, JSONException {
        JSONObject root=read(f);
        root.put("entries",records);
        write(f,root);
    }

    private static void write(File f,JSONObject value) throws IOException {
        byte[] bytes=value.toString().getBytes(StandardCharsets.UTF_8);
        if(bytes.length>LIMIT) throw new IOException("Forschungsregister überschreitet 16 MiB");
        File tmp=new File(f.getParentFile(),f.getName()+".tmp");
        Files.write(tmp.toPath(),bytes);
        try { Files.move(tmp.toPath(),f.toPath(),StandardCopyOption.ATOMIC_MOVE,StandardCopyOption.REPLACE_EXISTING); }
        catch(AtomicMoveNotSupportedException e){ Files.move(tmp.toPath(),f.toPath(),StandardCopyOption.REPLACE_EXISTING); }
    }
    private ProjectTags(){}
}
