-- Django model schema for the questionnaires app (pg_dump --schema-only), used to test EF adoption of a Django database.
-- Regenerate with scripts/django-schema.sh while Backend/ still exists.
CREATE TABLE public.auth_user (id serial PRIMARY KEY);
CREATE TABLE public.questionnaires_battery (
    id uuid NOT NULL,
    battery_type_id uuid NOT NULL,
    name character varying(255) NOT NULL,
    share_token uuid NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL
);
CREATE TABLE public.questionnaires_batterytype (
    id uuid NOT NULL,
    owner_id integer,
    title character varying(255) NOT NULL,
    description text,
    questionnaire_type_ids jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL
);
CREATE TABLE public.questionnaires_questionnaire (
    id uuid NOT NULL,
    questionnaire_type_id uuid NOT NULL,
    battery_id uuid,
    battery_order integer,
    name character varying(255) NOT NULL,
    share_token uuid NOT NULL,
    answers_json jsonb NOT NULL,
    questionnaire_json_snapshot jsonb NOT NULL,
    metrics_json jsonb NOT NULL,
    submitted_at timestamp with time zone,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL,
    CONSTRAINT questionnaires_questionnaire_battery_order_check CHECK ((battery_order >= 0))
);
CREATE TABLE public.questionnaires_questionnairetype (
    id uuid NOT NULL,
    owner_id integer,
    title character varying(255) NOT NULL,
    questionnaire_json jsonb NOT NULL,
    created_at timestamp with time zone NOT NULL,
    updated_at timestamp with time zone NOT NULL
);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_battery_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_battery_share_token_key UNIQUE (share_token);
ALTER TABLE ONLY public.questionnaires_batterytype
    ADD CONSTRAINT questionnaires_batterytype_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_questionnaire_pkey PRIMARY KEY (id);
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_questionnaire_share_token_key UNIQUE (share_token);
ALTER TABLE ONLY public.questionnaires_questionnairetype
    ADD CONSTRAINT questionnaires_questionnairetype_pkey PRIMARY KEY (id);
CREATE INDEX questionnaires_battery_battery_type_id_8895d766 ON public.questionnaires_battery USING btree (battery_type_id);
CREATE INDEX questionnaires_batterytype_owner_id_37d17dd4 ON public.questionnaires_batterytype USING btree (owner_id);
CREATE INDEX questionnaires_questionnaire_battery_id_fb04baeb ON public.questionnaires_questionnaire USING btree (battery_id);
CREATE INDEX questionnaires_questionnaire_questionnaire_type_id_4709d858 ON public.questionnaires_questionnaire USING btree (questionnaire_type_id);
CREATE INDEX questionnaires_questionnairetype_owner_id_33ca2bd1 ON public.questionnaires_questionnairetype USING btree (owner_id);
ALTER TABLE ONLY public.questionnaires_battery
    ADD CONSTRAINT questionnaires_batte_battery_type_id_8895d766_fk_questionn FOREIGN KEY (battery_type_id) REFERENCES public.questionnaires_batterytype(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_batterytype
    ADD CONSTRAINT questionnaires_batterytype_owner_id_37d17dd4_fk_auth_user_id FOREIGN KEY (owner_id) REFERENCES public.auth_user(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_quest_battery_id_fb04baeb_fk_questionn FOREIGN KEY (battery_id) REFERENCES public.questionnaires_battery(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnairetype
    ADD CONSTRAINT questionnaires_quest_owner_id_33ca2bd1_fk_auth_user FOREIGN KEY (owner_id) REFERENCES public.auth_user(id) DEFERRABLE INITIALLY DEFERRED;
ALTER TABLE ONLY public.questionnaires_questionnaire
    ADD CONSTRAINT questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn FOREIGN KEY (questionnaire_type_id) REFERENCES public.questionnaires_questionnairetype(id) DEFERRABLE INITIALLY DEFERRED;
