package com.biblioflow.mobile.data.dao

import com.biblioflow.mobile.data.dto.CategoryDto
import com.biblioflow.mobile.domain.model.Category
import io.github.jan.supabase.SupabaseClient
import io.github.jan.supabase.postgrest.postgrest
import io.github.jan.supabase.postgrest.query.Columns
import io.github.jan.supabase.postgrest.query.Order

interface CategoryDao {
    suspend fun fetchCategories(): List<Category>
}

class SupabaseCategoryDao(private val client: SupabaseClient) : CategoryDao {
    override suspend fun fetchCategories(): List<Category> =
        client.postgrest["categories"]
            .select(Columns.list("id", "name")) {
                order("name", Order.ASCENDING)
            }
            .decodeList<CategoryDto>()
            .map(CategoryDto::toDomain)
}
